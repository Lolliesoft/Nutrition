using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

// Only the selected entry and explicitly approved earlier portions may be updated.
// Keep the original SQLite values for a one-step undo, including NULL and full precision.
internal sealed class DiaryCorrections(SqliteConnection database, bool android)
{
    internal sealed record Row(long Id, string Day, string Meal, string Name, string Portion,
        IReadOnlyDictionary<string, object> Cells, JsonObject Details, int Mask)
    {
        internal string Caption => $"{Day} · {Meal} · {Portion}";
        internal string Marker => Mask == 0 ? "" : "User corrected · " + NutritionField.CorrectedNames(Mask);
    }
    internal sealed record Preview(Row Original, NutritionField Field, double Amount, Row[] Candidates, bool Limited);
    internal sealed record Change(Row Before, Row After);
    internal sealed record Undo(NutritionField Field, Change[] Edits, string Batch,
        PortionFix? Added, PortionFix? Previous);

    private string DetailsColumn => android ? "nutrition_details" : "additional_nutrients";
    private string? Column(NutritionField field) => android && field.Index >= 4 ? null : field.WindowsColumn;
    private static InvalidOperationException Changed() =>
        new("The diary changed. Reopen this entry and review the amounts again.");

    internal static bool TryAmount(string? text, out double value)
    {
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        return (double.TryParse(text?.Trim(), style, CultureInfo.CurrentCulture, out value) ||
            double.TryParse(text?.Trim(), style, CultureInfo.InvariantCulture, out value))
            && double.IsFinite(value) && value >= 0 && value <= 999999999;
    }

    private Row Decode(SqliteDataReader reader)
    {
        var cells = Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, reader.GetValue);
        var details = Parse(cells[DetailsColumn]);
        int mask = 0;
        if (details["Corrections"] is JsonNode node &&
            (node is not JsonValue bits || !bits.TryGetValue(out mask) || mask is < 0 or > 0xFFFFFF))
            throw new InvalidDataException("This entry has unreadable correction information.");
        string portion = "Logged portion";
        if (android && cells["grams"] is double grams) portion = $"{grams:G} g";
        else if (cells["serving"] is string label && cells["quantity"] is double count)
            portion = count == 1 ? label : $"{count:G} × {label}";
        return new((long)cells["id"], (string)cells["day"], (string)cells["meal"], (string)cells["name"],
            portion, cells, details, mask);
    }

    private static JsonObject Parse(object raw)
    {
        if (raw is DBNull) return new();
        try
        {
            if (raw is string json && JsonNode.Parse(json) is JsonObject obj)
            {
                _ = obj.Count; // Reject duplicate property names before editing.
                return obj;
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        { throw new InvalidDataException("This entry has unreadable nutrition data.", e); }
        throw new InvalidDataException("This entry has unreadable nutrition data.");
    }

    internal Row Read(long id, SqliteTransaction? tx = null)
    {
        using var cmd = database.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT * FROM entries WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Decode(reader) : throw Changed();
    }

    internal static string Recorded(Row row, NutritionField field) =>
        Current(row, field) is double value ? $"{value:G} {field.Unit}" : "Missing";

    internal static double? Current(Row row, NutritionField field)
    {
        if ((!row.Cells.ContainsKey("nutrition_details") || field.Index < 4) && field.WindowsColumn is string column)
            return row.Cells[column] is DBNull ? null : Convert.ToDouble(row.Cells[column], CultureInfo.InvariantCulture);
        if (row.Details[field.Property] is not JsonNode node) return null;
        if (node is JsonValue number && number.TryGetValue<double>(out var value) && double.IsFinite(value))
            return value;
        throw new InvalidDataException($"The stored {field.Name} value cannot be read.");
    }

    private bool Match(Row original, Row other, NutritionField field)
    {
        if (other.Name != original.Name || string.CompareOrdinal(other.Day, original.Day) >= 0 ||
            Current(other, field) != null || (other.Mask & field.Flag) != 0) return false;
        // Same identity, same actual serving and same other values. Different meal names are fine.
        foreach (var key in original.Cells.Keys)
        {
            if (key is "id" or "meal" or "day" or "windows_origin" or "transfer_id" || key == DetailsColumn ||
                key == Column(field)) continue;
            if (!Equals(original.Cells[key], other.Cells[key])) return false;
        }
        JsonObject OtherDetails(Row row)
        {
            var copy = row.Details.DeepClone().AsObject();
            copy.Remove("Corrections");
            copy.Remove(field.Property);
            return copy;
        }
        return JsonNode.DeepEquals(OtherDetails(original), OtherDetails(other));
    }

    private void RequireUnchanged(Row row, SqliteTransaction tx)
    {
        var now = Read(row.Id, tx);
        if (row.Cells.Count != now.Cells.Count || row.Cells.Any(pair =>
            !now.Cells.TryGetValue(pair.Key, out var found) || !Equals(pair.Value, found))) throw Changed();
    }

    internal Preview Review(Row row, NutritionField field, double amount, bool earlier)
    {
        if (field != NutritionField.Food[field.Index] || !double.IsFinite(amount) || amount is < 0 or > 999999999)
            throw new ArgumentException("Enter a non-negative amount up to 999999999.");
        if (Current(row, field) == amount) throw new ArgumentException("This amount is already recorded.");
        using var tx = database.BeginTransaction(deferred: true);
        RequireUnchanged(row, tx);
        if (!earlier || row.Portion == "Logged portion") return new(row, field, amount, [], false);
        using var query = database.CreateCommand();
        query.Transaction = tx;
        query.CommandText = "SELECT * FROM entries WHERE name=$name AND day<$day ORDER BY day DESC,id DESC";
        query.Parameters.AddWithValue("$name", row.Name);
        query.Parameters.AddWithValue("$day", row.Day);
        var matches = new List<Row>();
        using var reader = query.ExecuteReader();
        while (reader.Read())
        {
            var candidate = Decode(reader);
            if (!Match(row, candidate, field)) continue;
            if (matches.Count == 100) return new(row, field, amount, matches.ToArray(), true);
            matches.Add(candidate);
        }
        return new(row, field, amount, matches.ToArray(), false);
    }

    internal static PortionFix? Template(Preview review)
    {
        var row = review.Original;
        if (row.Portion == "Logged portion") return null;
        var (unit, count) = row.Cells.TryGetValue("grams", out var value) && value is double grams
            ? ("g", grams) : ((string)row.Cells["serving"], (double)row.Cells["quantity"]);
        return new(row.Name, unit, count, review.Field.Index,
            NutritionField.Food.Select(f => Current(row, f)).ToArray(), review.Amount);
    }

    internal Undo Apply(Preview review, IReadOnlyCollection<long> chosen, bool remember = false)
    {
        if (chosen.Count != chosen.Distinct().Count() || chosen.Any(id => !review.Candidates.Any(c => c.Id == id)))
            throw new ArgumentException("Review the selected dates again.");
        var field = review.Field;
        var rows = review.Candidates.Where(c => chosen.Contains(c.Id)).Prepend(review.Original);
        using var tx = database.BeginTransaction();
        var storage = new ReportStorage(database);
        var batch = Guid.NewGuid().ToString("N");
        var rule = remember ? Template(review) ?? throw Changed() : null;
        var previous = rule == null ? null : storage.SetRule(tx, rule, rule);
        var changes = new List<Change>();
        foreach (var row in rows)
        {
            RequireUnchanged(row, tx);
            if (row != review.Original && !Match(review.Original, row, field)) throw Changed();
            var details = row.Details.DeepClone().AsObject();
            details["Corrections"] = row.Mask | field.Flag;
            if (Column(field) == null) details[field.Property] = review.Amount;
            object? sources = null;
            if (!android && row.Cells["nutrient_sources"] is string raw &&
                field.Property is "Carbs" or "AddedSugars" or "Potassium" or "Phosphorus")
            {
                var obj = Parse(raw);
                obj.Remove(field.Property == "Carbs" ? "AvailableCarbohydrate" : field.Property);
                sources = obj.ToJsonString();
            }
            Write(tx, row.Id, field, details.ToJsonString(), review.Amount, sources);
            storage.Record(tx, batch, row, field, review.Amount);
            changes.Add(new(row, Read(row.Id, tx)));
        }
        tx.Commit();
        return new(field, changes.ToArray(), batch, rule, previous);
    }

    internal void Revert(Undo action)
    {
        using var tx = database.BeginTransaction();
        var storage = new ReportStorage(database);
        if (action.Added != null) storage.SetRule(tx, action.Added, action.Previous, undo: true);
        storage.RevertHistory(tx, action.Batch);
        foreach (var edit in action.Edits)
        {
            RequireUnchanged(edit.After, tx);
            var cells = edit.Before.Cells;
            Write(tx, edit.Before.Id, action.Field, cells[DetailsColumn],
                Column(action.Field) is string column ? cells[column] : DBNull.Value,
                android ? null : cells["nutrient_sources"]);
        }
        tx.Commit();
    }

    private void Write(SqliteTransaction tx, long id, NutritionField field, object details, object value, object? sources)
    {
        if (field != NutritionField.Food[field.Index]) throw new ArgumentException("Choose a nutrient.");
        using var cmd = database.CreateCommand();
        cmd.Transaction = tx;
        string assignments = DetailsColumn + "=$details";
        cmd.Parameters.AddWithValue("$details", details);
        if (Column(field) is string col)
        {
            assignments += "," + col + "=$value";
            cmd.Parameters.AddWithValue("$value", value);
        }
        if (sources != null)
        {
            assignments += ",nutrient_sources=$sources";
            cmd.Parameters.AddWithValue("$sources", sources);
        }
        cmd.CommandText = $"UPDATE entries SET {assignments} WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw Changed();
    }
}
