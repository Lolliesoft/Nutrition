using System.Globalization;
using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record ScanReminder(EntryDestination Destination, DateOnly Day, string Meal)
{
    internal string Description => $"{(Destination == EntryDestination.Diary ? "Diary" : "Plan")} · {Meal} · {Day:MMM d}";
}

internal sealed record ScanUndo(string Token, EntryDestination Destination, DateOnly Day, string Meal, int Count);
internal sealed record ScanDefaults(ProductSource Source, string Key, string Serving, double Amount, PortionUnit Unit)
{
    internal bool Matches(SavedProduct product) => product.Source == Source && product.Key == Key && product.Serving == Serving
        && (Unit == PortionUnit.Servings || Unit == PortionUnit.Grams && product.Nutrition.Details.ServingMeasurements?.Weight != null)
        && ServingMeasurements.PositiveAmount(Amount) != null;

    internal string Description => Unit == PortionUnit.Grams ? $"{Amount:0.##} g"
        : Amount == 1 ? "1 serving" : $"{Amount:0.##} servings";

    internal string DescribeFor(SavedProduct product) =>
        Matches(product) && product.ForRecipe().ForPortion(Amount, Unit)?.Nutrition.Calories is double calories &&
            double.IsFinite(calories)
            ? $"{Description} · {Nutrition.FormatCalories(calories)}" : Description;
}

// Explicitly preserve the source and the unscaled label, including ingredient evidence.
// A resumed list must work even after an offline catalog update or library edit.
internal sealed record PendingLabel(ProductSource? Source, string? Key, string Name, string? Serving,
    Nutrition Nutrition, double Amount, PortionUnit Unit, int? FoodId = null, MealEdit? Editing = null)
{
    internal static PendingLabel From(ScanPortion p) => p.Product is { } product
        ? new(product.Source, product.Key, product.Name, product.Serving, product.Nutrition, p.Amount, p.Unit)
        : new(null, null, p.Food!.Name, p.Food.Serving, p.Food.Nutrition, p.Food.Amount, p.Food.Unit, p.Food.FoodId);

    internal ScanPortion Restore()
    {
        if (!Enum.IsDefined(Unit) || ServingMeasurements.PositiveAmount(Amount) == null)
            throw new InvalidDataException("Invalid scan list amount.");
        if (Source == null)
        {
            var food = new RecipeIngredient(Name, Amount, Serving, FoodId, Nutrition) { Unit = Unit };
            if (Key != null || !food.IsValid)
                throw new InvalidDataException("Invalid food in the scan list.");
            return new(food);
        }
        if (!Enum.IsDefined(Source.Value) || string.IsNullOrWhiteSpace(Key) || FoodId != null
            || string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(Serving))
            throw new InvalidDataException("Invalid pending barcode label.");
        var product = new SavedProduct(Key, Name, Serving, Nutrition) { Source = Source.Value };
        if (GlobalTradeItemNumber.Normalize(product.Barcode) == null
            || !new ScanDefaults(Source.Value, Key, Serving, Amount, Unit).Matches(product))
            throw new InvalidDataException("Invalid pending barcode portion.");
        return new(product, Amount, Unit);
    }
}

internal sealed partial class DiaryStore
{
    // v38 created these tables lazily. Retain existing lists during the v39 upgrade.
    private static void EnsureScanStorage(SqliteCommand cmd)
    {
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS scan_pending (
                destination INTEGER PRIMARY KEY, token TEXT NOT NULL, day TEXT NOT NULL, meal TEXT NOT NULL, items TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS scan_defaults (
                sequence INTEGER PRIMARY KEY, barcode TEXT NOT NULL, source INTEGER NOT NULL, product TEXT NOT NULL,
                serving TEXT NOT NULL, amount REAL NOT NULL, unit INTEGER NOT NULL, UNIQUE (barcode, source, product));
            CREATE TABLE IF NOT EXISTS scan_undo (
                destination INTEGER NOT NULL, entry_id INTEGER NOT NULL, token TEXT NOT NULL, PRIMARY KEY(destination, entry_id));
            """;
        cmd.ExecuteNonQuery();
    }

    private static void ClearScanUndo(SqliteCommand cmd)
    {
        cmd.Parameters.Clear();
        foreach (var target in Enum.GetValues<EntryDestination>())
            foreach (var action in new[] { "UPDATE", "DELETE", "INSERT" })
            {
                cmd.CommandText = $"DROP TRIGGER IF EXISTS main.scan_undo_{(int)target}_{action};";
                cmd.ExecuteNonQuery();
            }
        cmd.CommandText = "DELETE FROM main.scan_undo;";
        cmd.ExecuteNonQuery();
    }

    internal (ScanMeal? Pending, ScanUndo? Undo) ReadScanner(EntryDestination destination)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        ScanMeal? pending = null;
        cmd.CommandText = "SELECT token,day,meal,items FROM scan_pending WHERE destination=$dest;";
        cmd.Parameters.AddWithValue("$dest", (int)destination);
        using (var row = cmd.ExecuteReader())
        {
            if (row.Read())
            {
                pending = new(ReadDayKey(row.GetString(1)), row.GetString(2), destination) { Token = row.GetString(0) };
                pending.Items.AddRange(ReadPendingItems(row.GetString(3), out var editing));
                pending.Editing = editing;
            }
        }
        return (pending, ReadScanUndo(cmd, destination));
    }

    private static ScanPortion[] ReadPendingItems(string json, out MealEdit? editing)
    {
        try
        {
            var items = JsonSerializer.Deserialize(json, DiaryJsonContext.Default.PendingLabelArray);
            if (items is not { Length: > 0 } || items.Any(item => item == null))
                throw new InvalidDataException("The scan list is incomplete.");
            editing = items[0].Editing;
            if (editing != null && (editing.Id < 1 || string.IsNullOrWhiteSpace(editing.SourceMeal) || string.IsNullOrWhiteSpace(editing.Name) || editing.Signature is not { Length: 64 }))
                throw new InvalidDataException("Invalid saved meal link.");
            return items.Select(item => item.Restore()).ToArray();
        }
        catch (JsonException e) { throw new InvalidDataException("The scan list is unreadable.", e); }
    }

    private static ScanReminder[] ReadScanReminders(SqliteCommand cmd)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = "SELECT destination,day,meal FROM scan_pending ORDER BY destination;";
        using var rows = cmd.ExecuteReader();
        var lists = new List<ScanReminder>();
        while (rows.Read())
            lists.Add(new((EntryDestination)rows.GetInt32(0), ReadDayKey(rows.GetString(1)), rows.GetString(2)));
        return lists.ToArray();
    }

    private static (int Lists, int Choices) ValidateScanBackup(SqliteCommand cmd)
    {
        int lists = 0, choices = 0;
        var destinations = new HashSet<EntryDestination>();
        cmd.CommandText = "SELECT destination,token,day,meal,items FROM scan_pending;";
        using (var rows = cmd.ExecuteReader())
        {
            while (rows.Read())
            {
                var dest = (EntryDestination)rows.GetInt32(0);
                if (!Enum.IsDefined(dest) || !destinations.Add(dest) || !Guid.TryParseExact(rows.GetString(1), "N", out _)
                    || string.IsNullOrWhiteSpace(rows.GetString(3)))
                    throw new InvalidDataException("Invalid unfinished scan list.");
                _ = ReadDayKey(rows.GetString(2));
                _ = ReadPendingItems(rows.GetString(4), out _);
                lists++;
            }
        }
        cmd.CommandText = "SELECT barcode,source,product,serving,amount,unit FROM scan_defaults;";
        using (var rows = cmd.ExecuteReader())
        {
            while (rows.Read())
            {
                if (GlobalTradeItemNumber.Normalize(rows.GetString(0)) != rows.GetString(0)
                    || !Enum.IsDefined((ProductSource)rows.GetInt32(1)) || string.IsNullOrWhiteSpace(rows.GetString(2))
                    || string.IsNullOrWhiteSpace(rows.GetString(3)) || ServingMeasurements.PositiveAmount(rows.GetDouble(4)) == null
                    || !Enum.IsDefined((PortionUnit)rows.GetInt32(5)))
                    throw new InvalidDataException("Invalid remembered barcode choice.");
                choices++;
            }
        }
        return (lists, choices);
    }

    // Always retire the source list inside the destination's transaction, even when
    // sending diary scans to the planner. A separate list there belongs to the user.
    private bool FinishScanList(SqliteCommand cmd, ScanReview review)
    {
        if (review.Generation != EntryGeneration || !MatchesQueue(cmd, review.Origin, review.ScanToken)) return false;
        cmd.CommandText = "DELETE FROM scan_pending WHERE destination=$dest;";
        cmd.ExecuteNonQuery();
        cmd.Parameters.Clear();
        return true;
    }

    private static bool MatchesQueue(SqliteCommand cmd, EntryDestination dest, string? token)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = "SELECT token FROM scan_pending WHERE destination=$dest;";
        cmd.Parameters.AddWithValue("$dest", (int)dest);
        return (string?)cmd.ExecuteScalar() == token;
    }

    internal void UpdateScans(ScanMeal list, ScanPortion[] items, string? meal = null, DateOnly? day = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var token = WriteScans(cmd, list, items, meal, day);
        tx.Commit();
        ApplyScans(list, items, token, meal, day);
    }

    private static string? WriteScans(SqliteCommand cmd, ScanMeal list, ScanPortion[] items,
        string? meal = null, DateOnly? day = null)
    {
        meal ??= list.Meal;
        var token = items.Length == 0 ? null : Guid.NewGuid().ToString("N");
        if (!MatchesQueue(cmd, list.Destination, list.Token))
            throw new InvalidDataException("This scan list changed. Reopen barcode lookup.");
        if (token == null)
            cmd.CommandText = "DELETE FROM scan_pending WHERE destination=$dest;";
        else
        {
            cmd.CommandText = "INSERT OR REPLACE INTO scan_pending VALUES ($dest,$token,$day,$meal,$items);";
            cmd.Parameters.AddWithValue("$token", token);
            cmd.Parameters.AddWithValue("$day", DayKey(day ?? list.Day));
            cmd.Parameters.AddWithValue("$meal", meal);
            var portions = items.Select(PendingLabel.From).ToArray();
            portions[0] = portions[0] with { Editing = list.Editing };
            cmd.Parameters.AddWithValue("$items", JsonSerializer.Serialize(portions,
                DiaryJsonContext.Default.PendingLabelArray));
        }
        cmd.ExecuteNonQuery();
        return token;
    }

    private static void ApplyScans(ScanMeal list, ScanPortion[] items, string? token, string? meal = null,
        DateOnly? day = null)
    {
        list.Token = token;
        list.Meal = meal ?? list.Meal;
        list.Day = day ?? list.Day;
        list.Items.Clear();
        list.Items.AddRange(items);
    }

    // Each scan sees the saved editions and previous portions from the same diary snapshot.
    internal (IReadOnlyList<SavedProduct> Labels, ScanDefaults[] Defaults) ReadBarcodeSelection(string barcode, bool includeDefaults)
    {
        if (GlobalTradeItemNumber.Normalize(barcode) is not string code) return ([], []);
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        var labels = ReadProducts(cmd, code);
        if (!includeDefaults) return (labels, []);
        cmd.Parameters.Clear();
        return (labels, ReadScanDefaults(cmd, code));
    }

    internal ScanDefaults[] ReadScanDefaults(string barcode)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        return ReadScanDefaults(cmd, GlobalTradeItemNumber.Normalize(barcode) ?? "");
    }

    private static ScanDefaults[] ReadScanDefaults(SqliteCommand cmd, string barcode)
    {
        cmd.CommandText = "SELECT source,product,serving,amount,unit FROM scan_defaults WHERE barcode=$code ORDER BY sequence DESC;";
        cmd.Parameters.AddWithValue("$code", barcode);
        using var row = cmd.ExecuteReader();
        var result = new List<ScanDefaults>();
        while (row.Read())
            result.Add(new((ProductSource)row.GetInt32(0), row.GetString(1), row.GetString(2), row.GetDouble(3), (PortionUnit)row.GetInt32(4)));
        return result.ToArray();
    }

    internal void ForgetScans(string barcode)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM scan_defaults WHERE barcode=$code;";
        cmd.Parameters.AddWithValue("$code", GlobalTradeItemNumber.Normalize(barcode) ?? "");
        cmd.ExecuteNonQuery();
    }

    private static void RememberScan(SqliteCommand cmd, DiaryEntry entry)
    {
        var label = entry.Nutrition.Details.ProductSource;
        if (label == null || GlobalTradeItemNumber.Normalize(label.Barcode) is not string code
            || entry.Serving == null || (entry.Grams ?? entry.Quantity) is not double amount) return;
        cmd.Parameters.Clear();
        cmd.CommandText = """
            INSERT OR REPLACE INTO scan_defaults(barcode, source, product, serving, amount, unit)
            VALUES ($code,$source,$key,$serving,$amount,$unit);
            """;
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$source", (int)label.Source);
        cmd.Parameters.AddWithValue("$key", label.FdcId?.ToString(CultureInfo.InvariantCulture) ?? code);
        cmd.Parameters.AddWithValue("$serving", entry.Serving);
        cmd.Parameters.AddWithValue("$amount", amount);
        cmd.Parameters.AddWithValue("$unit", (int)(entry.Grams != null ? PortionUnit.Grams : PortionUnit.Servings));
        cmd.ExecuteNonQuery();
    }

    internal void SaveBarcode(DiaryEntry entry, EntryDestination destination)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        Save(db, tx, entry, destination);
        RememberScan(cmd, entry);
        CommitFoodLog(tx, entry.Day, destination == EntryDestination.Diary && entry.Id == 0 ? 1 : 0);
    }

    private static ScanUndo? ReadScanUndo(SqliteCommand cmd, EntryDestination dest)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = $"""
            SELECT u.token,e.day,e.meal,count(*) FROM scan_undo u
            JOIN {EntryTable(dest)} e ON e.id=u.entry_id WHERE u.destination=$dest GROUP BY u.token,e.day,e.meal;
            """;
        cmd.Parameters.AddWithValue("$dest", (int)dest);
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return null;
        var undo = new ScanUndo(row.GetString(0), dest, ReadDayKey(row.GetString(1)), row.GetString(2), row.GetInt32(3));
        return row.Read() ? null : undo;
    }

    private static void BeginScanUndo(SqliteCommand cmd, EntryDestination destination)
    {
        int dest = (int)destination;
        cmd.Parameters.Clear();
        cmd.CommandText = $"DELETE FROM scan_undo WHERE destination={dest};";
        cmd.ExecuteNonQuery();
        // Expire the whole batch if any member is edited, deleted, moved or replaced.
        foreach (var action in new[] { "UPDATE", "DELETE", "INSERT" })
        {
            string row = action == "INSERT" ? "NEW" : "OLD";
            cmd.CommandText = $"""
                CREATE TRIGGER IF NOT EXISTS scan_undo_{dest}_{action} AFTER {action} ON {EntryTable(destination)}
                WHEN EXISTS (SELECT 1 FROM scan_undo WHERE destination={dest} AND entry_id={row}.id)
                BEGIN DELETE FROM scan_undo WHERE destination={dest}; END;
                """;
            cmd.ExecuteNonQuery();
        }
    }

    internal bool TryUndoScans(ScanUndo undo)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (ReadScanUndo(cmd, undo.Destination) != undo) return false;
        cmd.CommandText = "DELETE FROM scan_undo WHERE destination=$dest AND token=$token RETURNING entry_id;";
        cmd.Parameters.AddWithValue("$token", undo.Token);
        var ids = new List<long>();
        using (var rows = cmd.ExecuteReader())
            while (rows.Read()) ids.Add(rows.GetInt64(0));
        if (ids.Count != undo.Count) return false;
        cmd.Parameters.Clear();
        cmd.CommandText = $"DELETE FROM {EntryTable(undo.Destination)} WHERE id=$id AND day=$day AND meal=$meal;";
        cmd.Parameters.AddWithValue("$day", DayKey(undo.Day));
        cmd.Parameters.AddWithValue("$meal", undo.Meal);
        var id = cmd.Parameters.Add("$id", SqliteType.Integer);
        foreach (var value in ids)
        {
            id.Value = value;
            if (cmd.ExecuteNonQuery() != 1) return false;
        }
        tx.Commit();
        return true;
    }
}
