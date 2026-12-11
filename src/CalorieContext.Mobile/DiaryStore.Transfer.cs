using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string DiaryTransferColumns = EntryColumns + ", transfer_id, windows_origin";

    private static void AddDiaryTransferIdentity(SqliteCommand command)
    {
        command.CommandText = "SELECT name FROM pragma_table_info('entries') WHERE name IN ('transfer_id', 'windows_origin');";
        var columns = new HashSet<string>(StringComparer.Ordinal);
        using (var rows = command.ExecuteReader())
            while (rows.Read()) columns.Add(rows.GetString(0));
        if (!columns.Contains("transfer_id"))
        {
            command.CommandText = "ALTER TABLE entries ADD COLUMN transfer_id TEXT;";
            command.ExecuteNonQuery();
        }
        if (!columns.Contains("windows_origin"))
        {
            command.CommandText = "ALTER TABLE entries ADD COLUMN windows_origin TEXT;";
            command.ExecuteNonQuery();
        }
        command.CommandText = """
            UPDATE entries SET transfer_id = lower(hex(randomblob(16))) WHERE transfer_id IS NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS entries_transfer_id ON entries(transfer_id);
            CREATE TRIGGER IF NOT EXISTS entries_transfer_identity AFTER INSERT ON entries
            WHEN NEW.transfer_id IS NULL BEGIN
                UPDATE entries SET transfer_id = lower(hex(randomblob(16))) WHERE id = NEW.id;
            END;
            """;
        command.ExecuteNonQuery();
    }

    internal AndroidDiaryFile ReadDiaryTransfer(DateOnly from, DateOnly through)
    {
        if (from > through)
            throw new ArgumentException("Choose an end date on or after the start date.");

        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"""
            SELECT {DiaryTransferColumns} FROM entries WHERE day BETWEEN $first AND $last ORDER BY day, id;
            """;
        BindDateRange(command, from, through);
        using var rows = command.ExecuteReader();
        var entries = new List<AndroidDiaryFood>();
        while (rows.Read())
        {
            var entry = ReadEntry(rows);
            if (rows.IsDBNull(13) || !Guid.TryParseExact(rows.GetString(13), "N", out var id))
                throw new InvalidDataException("A diary entry has an unreadable transfer ID.");

            entries.Add(TransferSnapshot(entry, id, rows.IsDBNull(14) ? null : rows.GetString(14)));
        }
        return new(from, through, entries.ToArray());
    }

    private static (string Serving, double Quantity) TransferPortion(DiaryEntry entry) => entry switch
    {
        { Grams: double grams } => ("g", grams),
        { Serving: string label, Quantity: double count } when !string.IsNullOrWhiteSpace(label) => (label, count),
        _ => ("Logged portion", 1d)
    };

    private static AndroidDiaryFood TransferSnapshot(DiaryEntry entry, Guid id, string? windowsOrigin = null)
    {
        var (serving, quantity) = TransferPortion(entry);
        var nutrition = entry.Nutrition;
        var details = nutrition.Details;
        return new(id, entry.Day, entry.Meal, entry.Name, serving, quantity,
            new(nutrition.Calories, nutrition.Protein, nutrition.Carbs, nutrition.Fat, details.Fiber,
                details.SaturatedFat, details.Cholesterol, details.Sodium, details.TotalSugars, details.Calcium,
                details.AddedSugars, details.Potassium, details.Phosphorus,
                new(details.TransFat, details.VitaminD, details.Iron, details.Magnesium, details.Zinc, details.Selenium)), windowsOrigin);
    }

    private enum WindowsDiaryStatus { Add, AlreadyPresent, Review }

    private sealed record WindowsDiaryItem(BackupEntry Source, WindowsDiaryStatus Status,
        WindowsDiaryChange? Change = null, string? KeepKey = null);

    private static WindowsDiaryItem[] PlanWindowsDiaryImport(SqliteConnection db, SqliteTransaction transaction,
        IReadOnlyList<BackupEntry> entries, IReadOnlySet<string> history)
    {
        var keys = entries.Select(entry => entry.TransferId).OfType<Guid>().ToHashSet();
        var matches = new Dictionary<Guid, DiaryEntry>();
        if (keys.Count > 0)
        {
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT {DiaryTransferColumns} FROM entries;";
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                if (!rows.IsDBNull(13) && Guid.TryParseExact(rows.GetString(13), "N", out var id) && keys.Contains(id))
                    matches.Add(id, ReadEntry(rows));
            }
        }
        return entries.Select(PlanEntry).ToArray();

        WindowsDiaryItem PlanEntry(BackupEntry item)
        {
            if (item.TransferId is not Guid id || !matches.TryGetValue(id, out var current))
                return new(item, history.Contains(DiaryHistoryKey(item)) ? WindowsDiaryStatus.AlreadyPresent : WindowsDiaryStatus.Add);

            var fromWindows = TransferSnapshot(item.Entry, id);
            if (fromWindows == TransferSnapshot(current, id))
                return new(item, WindowsDiaryStatus.AlreadyPresent);
            string keepKey = "keep-android:" + fromWindows.SnapshotFingerprint();
            return history.Contains(keepKey)
                ? new(item, WindowsDiaryStatus.AlreadyPresent)
                : new(item, WindowsDiaryStatus.Review, new(id, current, item.Entry), keepKey);
        }
    }

    private static string DiaryHistoryKey(BackupEntry item) => item.TransferId is Guid id
        ? $"linked-diary:{id:N}" : item.Fingerprint;

    private static DiaryEntry MergeWindowsDiaryChange(WindowsDiaryChange change)
    {
        var android = change.Android;
        var windows = change.Windows;
        bool samePortion = TransferPortion(android) == TransferPortion(windows);
        var merged = windows with
        {
            Id = android.Id,
            Grams = samePortion ? android.Grams : windows.Grams,
            Serving = samePortion ? android.Serving : windows.Serving,
            Quantity = samePortion ? android.Quantity : windows.Quantity
        };
        if (android.Name != windows.Name)
            return merged;

        var details = android.Nutrition.Details;
        return merged with
        {
            FoodId = android.FoodId,
            Nutrition = windows.Nutrition with
            {
                Details = windows.Nutrition.Details with
                {
                    ProductSource = details.ProductSource, CustomFoodId = details.CustomFoodId, RecipeId = details.RecipeId,
                    CatalogCategory = details.CatalogCategory, CatalogDrink = details.CatalogDrink, Ingredients = details.Ingredients
                }
            }
        };
    }
}
