using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string PantryTable = "pantry_items";
    private const string LegacyPantryColumns = "id, name, amount, unit, location, low_at, best_before";
    private const string PantryColumns = LegacyPantryColumns + ", barcode";

    private static void AddPantryBarcodes(SqliteCommand command)
    {
        foreach (var table in new[] { PantryTable, PantryCookTable })
        {
            command.CommandText = $"SELECT 1 FROM pragma_table_info('{table}') WHERE name='barcode';";
            if (command.ExecuteScalar() != null) continue;
            command.CommandText = $"ALTER TABLE {table} ADD COLUMN barcode TEXT;";
            command.ExecuteNonQuery();
        }
    }

    private static void CreatePantryTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {PantryTable} (
                id TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL CHECK (length(trim(name)) > 0),
                amount REAL NOT NULL CHECK (amount >= 0),
                unit TEXT NOT NULL CHECK (length(trim(unit)) > 0),
                location INTEGER NOT NULL CHECK (location BETWEEN 0 AND 3),
                low_at REAL CHECK (low_at >= 0),
                best_before TEXT
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<PantryItem> ReadPantry()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadPantry(command);
    }

    private static List<PantryItem> ReadPantry(SqliteCommand command, bool barcodes = true)
    {
        var columns = barcodes ? PantryColumns : LegacyPantryColumns + ", NULL";
        command.CommandText = $"SELECT {columns} FROM main.{PantryTable} ORDER BY location, name COLLATE NOCASE, best_before, id;";
        var items = new List<PantryItem>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            var item = ReadPantryItem(rows);
            if (!ids.Add(item.Id))
                throw new InvalidDataException("This pantry contains a repeated item ID.");
            items.Add(item);
        }
        return items;
    }

    private static PantryItem ReadPantryItem(SqliteDataReader row)
    {
        if (row.GetValue(0) is not string id || row.GetValue(1) is not string name ||
            row.GetValue(2) is not (double or long) || row.GetValue(3) is not string unit ||
            row.GetValue(4) is not (long and >= 0L and <= 3L) ||
            row.GetValue(5) is not (DBNull or double or long) || row.GetValue(6) is not (DBNull or string)
            || row.GetValue(7) is not (DBNull or string))
            throw new InvalidDataException("A pantry entry is unreadable.");
        var item = new PantryItem(id, name, row.GetDouble(2), unit, (PantryLocation)row.GetInt32(4),
            Amount(row, 5), row.IsDBNull(6) ? null : ReadDayKey(row.GetString(6)), row.IsDBNull(7) ? null : row.GetString(7));
        return item.IsValid ? item : throw new InvalidDataException("A pantry entry contains invalid details.");
    }

    internal bool TrySavePantryItem(PantryItem? reviewed, PantryItem? replacement,
        MealPlanWeek? week = null, ShoppingItem? source = null)
    {
        if (replacement is { IsValid: false })
            throw new ArgumentException("Check the pantry item and quantity.", nameof(replacement));
        if (reviewed is null && replacement is null)
            return false;
        if (reviewed is not null && replacement is not null && reviewed.Id != replacement.Id)
            return false;

        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (source is not null)
        {
            if (week is null || reviewed is not null || !source.IsDone ||
                replacement?.Id != PantryItem.ShoppingId(week.Value, source) ||
                !ReadSavedItems(command, week.Value).Contains(source))
                return false;
            command.Parameters.Clear();
        }

        if (!SaveBatch(command, reviewed, replacement)) return false;
        transaction.Commit();
        return true;
    }

    internal bool StockPurchases(MealPlanWeek week, IReadOnlyList<(ShoppingItem Item, PantryLocation Location)> selected)
    {
        if (selected.Count == 0) return false;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var purchased = ReadSavedItems(command, week).Where(i => i.IsChecked).ToHashSet();
        foreach (var (item, location) in selected)
        {
            if (!purchased.Remove(item) || item.Quantity is not { IsValid: true }) return false;
            var batch = PantryItem.FromShopping(week, item) with { Location = location };
            if (!batch.IsValid || !SaveBatch(command, null, batch)) return false;
        }
        transaction.Commit();
        return true;
    }

    private static bool SaveBatch(SqliteCommand command, PantryItem? reviewed, PantryItem? replacement)
    {
        command.Parameters.Clear();
        // Reject a second tap, a stale edit or a stale removal in the same write transaction.
        command.CommandText = $"SELECT {PantryColumns} FROM {PantryTable} WHERE id = $id;";
        command.Parameters.AddWithValue("$id", (reviewed ?? replacement!).Id);
        using (var row = command.ExecuteReader())
            if ((row.Read() ? ReadPantryItem(row) : null) != reviewed)
                return false;

        if (replacement is null)
            command.CommandText = $"DELETE FROM {PantryTable} WHERE id = $id;";
        else
        {
            command.CommandText = $"""
                INSERT INTO {PantryTable} ({PantryColumns})
                VALUES ($id, $name, $amount, $unit, $location, $low, $date, $code)
                ON CONFLICT(id) DO UPDATE SET name = excluded.name, amount = excluded.amount,
                    unit = excluded.unit, location = excluded.location, low_at = excluded.low_at, best_before = excluded.best_before,
                    barcode = excluded.barcode;
                """;
            command.Parameters.AddWithValue("$code", (object?)replacement.Barcode ?? DBNull.Value);
            command.Parameters.AddWithValue("$name", replacement.Name);
            command.Parameters.AddWithValue("$amount", replacement.Amount);
            command.Parameters.AddWithValue("$unit", replacement.Unit);
            command.Parameters.AddWithValue("$location", (int)replacement.Location);
            command.Parameters.AddWithValue("$low", (object?)replacement.LowAt ?? DBNull.Value);
            command.Parameters.AddWithValue("$date", replacement.BestBefore is { } date ? DayKey(date) : DBNull.Value);
        }
        if (command.ExecuteNonQuery() != 1)
            return false;
        if (reviewed is not null && reviewed != replacement)
        {
            // Editing any batch in the receipt retires the entire undo, even if restocked later.
            command.CommandText = $"DELETE FROM {PantryCookTable} WHERE EXISTS (SELECT 1 FROM {PantryCookTable} WHERE id = $id);";
            command.ExecuteNonQuery();
        }
        return true;
    }
}
