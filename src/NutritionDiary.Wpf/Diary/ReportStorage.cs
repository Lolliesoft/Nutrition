using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

[JsonSerializable(typeof(PersonalGoal[]))]
[JsonSerializable(typeof(ReportPreferences))]
internal partial class ReportDataJson : JsonSerializerContext;

internal sealed record CorrectionNote(long Id, string When, string DiaryDay, string Meal, string Description)
{
    public string Caption => $"{DiaryDay} · {Meal}\n{Description}\nEdited {DateTimeOffset.Parse(When).LocalDateTime:g}";
}

// Kept in the local diary so a backup contains the matching settings and history.
// Explicit transfers include preferences only. History never travels in a preferences file.
internal sealed class ReportStorage(SqliteConnection db)
{
    internal const string Schema = """
        CREATE TABLE IF NOT EXISTS nutrient_report_preferences(id INTEGER PRIMARY KEY CHECK(id=1), payload TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS nutrient_correction_history(
            id INTEGER PRIMARY KEY AUTOINCREMENT, batch TEXT, edited TEXT, day TEXT, meal TEXT, description TEXT);
        """;

    internal (int Targets, int Rules, int Edits) ValidateBackup()
    {
        if (Exists(null, "nutrient_report_preferences"))
        {
            using var check = Command(null, """
                SELECT count(*) FROM nutrient_report_preferences
                WHERE typeof(id) != 'integer' OR id != 1 OR typeof(payload) != 'text' OR length(payload)>16777216
                    OR (SELECT count(*) FROM nutrient_report_preferences)>1
                """);
            if ((long)check.ExecuteScalar()! != 0) throw new InvalidDataException(ReportPreferences.Invalid);
        }
        var settings = Read();
        if (!Exists(null, "nutrient_correction_history")) return (settings.Goals.Length, settings.Saved.Length, 0);
        using var query = Command(null, "SELECT id,batch,edited,day,meal,description FROM nutrient_correction_history LIMIT 501");
        using var reader = query.ExecuteReader();
        int count = 0;
        while (reader.Read())
        {
            if (++count > 500 || reader.GetValue(0) is not long id || id <= 0 ||
                reader.GetValue(1) is not string batch || !Guid.TryParseExact(batch, "N", out _) ||
                reader.GetValue(2) is not string at || !DateTimeOffset.TryParseExact(at, "O",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _) ||
                reader.GetValue(3) is not string day || !DateOnly.TryParseExact(day, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _) ||
                reader.GetValue(4) is not string meal || meal.Length > 8192 ||
                reader.GetValue(5) is not string caption || caption.Length > 32768)
                throw new InvalidDataException("The backup has unreadable nutrition edit history.");
        }
        return (settings.Goals.Length, settings.Saved.Length, count);
    }

    internal const string HistoryHelp = "The last 500 manual edits on this device. Removing a history item leaves the diary and saved corrections unchanged.";
    internal const string SavedHelp = "When logging a food, you can confirm a saved correction for the exact same name, serving and original nutrition. Removing it leaves previous entries unchanged.";
    internal const string TransferHelp = "Transfer daily nutrient targets, last report and saved corrections (including food names). Use the same passphrase on both devices. History and diary entries stay separate.";
    internal const string ReplaceHelp = "This replaces all daily nutrient targets, saved corrections and the last report on this device. Diary entries and edit history stay unchanged.";
    internal const string RememberHelp = "Offer this correction next time I log this exact portion";
    private static string Encode(ReportPreferences data) => JsonSerializer.Serialize(data, ReportDataJson.Default.ReportPreferences);

    private SqliteCommand Command(SqliteTransaction? tx, string sql)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd;
    }

    private bool Exists(SqliteTransaction? tx, string table)
    {
        using var cmd = Command(tx, "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$table");
        cmd.Parameters.AddWithValue("$table", table);
        return cmd.ExecuteScalar() != null;
    }

    // The dashboard and portion editors do not need to load or compare up to 500 saved corrections.
    internal PersonalGoal[] ReadGoals(SqliteTransaction? tx = null)
    {
        if (!Exists(tx, "nutrient_report_preferences")) return [];
        using var cmd = Command(tx, "SELECT json_extract(payload,'$.Goals') FROM nutrient_report_preferences WHERE id=1");
        if (cmd.ExecuteScalar() is not string json) return [];
        try
        {
            var goals = JsonSerializer.Deserialize(json, ReportDataJson.Default.PersonalGoalArray)
                ?? throw new InvalidDataException(ReportPreferences.Invalid);
            (ReportPreferences.Empty with { Goals = goals }).Validate();
            return goals;
        }
        catch (JsonException e) { throw new InvalidDataException(ReportPreferences.Invalid, e); }
    }

    internal ReportPreferences Read(SqliteTransaction? tx = null)
    {
        if (!Exists(tx, "nutrient_report_preferences")) return ReportPreferences.Empty;
        using var cmd = Command(tx, "SELECT payload FROM nutrient_report_preferences WHERE id=1");
        if (cmd.ExecuteScalar() is not string payload) return ReportPreferences.Empty;
        try
        {
            var data = JsonSerializer.Deserialize(payload, ReportDataJson.Default.ReportPreferences)
                ?? throw new InvalidDataException(ReportPreferences.Invalid);
            data.Validate();
            return data;
        }
        catch (JsonException e) { throw new InvalidDataException(ReportPreferences.Invalid, e); }
    }

    private void Write(SqliteTransaction tx, ReportPreferences data)
    {
        data.Validate();
        using var cmd = Command(tx, Schema + """

            INSERT OR REPLACE INTO nutrient_report_preferences(id,payload) VALUES(1,$data);
            """);
        cmd.Parameters.AddWithValue("$data", Encode(data));
        cmd.ExecuteNonQuery();
    }

    internal ReportPreferences Save(ReportPreferences next, ReportPreferences expected)
    {
        using var tx = db.BeginTransaction();
        if (Encode(Read(tx)) != Encode(expected))
            throw new InvalidOperationException("Report settings changed. Reopen the settings to review them.");
        Write(tx, next);
        tx.Commit();
        return next;
    }

    internal void Remember(int view, int measure)
    {
        using var tx = db.BeginTransaction();
        var current = Read(tx);
        if (view != current.View || measure != current.Measure)
            Write(tx, current with { View = view, Measure = measure });
        tx.Commit();
    }

    internal PortionFix? SetRule(SqliteTransaction tx, PortionFix slot, PortionFix? next, bool undo = false)
    {
        var current = Read(tx);
        var old = current.Saved.FirstOrDefault(slot.SameSlot);
        if (undo && old?.Amount != slot.Amount)
            throw new InvalidOperationException("This saved correction changed. Review saved corrections before editing again.");
        var remaining = current.Saved.Where(x => !slot.SameSlot(x)).ToArray();
        if (next != null && remaining.Length >= ReportPreferences.MaximumSaved)
            throw new InvalidOperationException("Remove a saved correction first or save without remembering it.");
        Write(tx, current with { Saved = next == null ? remaining : [next, ..remaining] });
        return old;
    }

    internal void Record(SqliteTransaction tx, string batch, DiaryCorrections.Row row, NutritionField field, double value)
    {
        using var cmd = Command(tx, Schema + """

            INSERT INTO nutrient_correction_history(batch,edited,day,meal,description)
                VALUES($batch,$edited,$day,$meal,$description);
            DELETE FROM nutrient_correction_history WHERE id <=
                (SELECT id FROM nutrient_correction_history ORDER BY id DESC LIMIT 1 OFFSET 500);
            """);
        cmd.Parameters.AddWithValue("$batch", batch);
        cmd.Parameters.AddWithValue("$edited", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$day", row.Day);
        cmd.Parameters.AddWithValue("$meal", row.Meal);
        cmd.Parameters.AddWithValue("$description", $"{row.Name} · {row.Portion}\n{field.Name} · " +
            $"{DiaryCorrections.Recorded(row, field)} → {value:G} {field.Unit}");
        cmd.ExecuteNonQuery();
    }

    internal CorrectionNote[] History()
    {
        if (!Exists(null, "nutrient_correction_history")) return [];
        using var cmd = Command(null, "SELECT id,edited,day,meal,description FROM nutrient_correction_history ORDER BY id DESC LIMIT 500");
        using var rows = cmd.ExecuteReader();
        var notes = new List<CorrectionNote>();
        while (rows.Read()) notes.Add(new(rows.GetInt64(0), rows.GetString(1), rows.GetString(2), rows.GetString(3), rows.GetString(4)));
        return notes.ToArray();
    }

    internal void Forget(CorrectionNote note)
    {
        using var cmd = Command(null, "DELETE FROM nutrient_correction_history WHERE id=$id AND edited=$edited");
        cmd.Parameters.AddWithValue("$id", note.Id);
        cmd.Parameters.AddWithValue("$edited", note.When);
        cmd.ExecuteNonQuery();
    }

    internal void RevertHistory(SqliteTransaction tx, string batch)
    {
        using var cmd = Command(tx, "DELETE FROM nutrient_correction_history WHERE batch=$batch");
        cmd.Parameters.AddWithValue("$batch", batch);
        cmd.ExecuteNonQuery();
    }
}
