using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string DiaryTransferColumns = EntryColumns + ", transfer_id, windows_origin";

    private static Guid ReadDiaryLink(SqliteDataReader row, int column)
    {
        if (row.GetValue(column) is not string { Length: 32 } text ||
            !Guid.TryParseExact(text, "N", out var id) || id == Guid.Empty)
            throw new InvalidDataException("A diary entry has an unreadable transfer ID.");
        return id;
    }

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

    internal CalendarExportPreview PreviewCalendarExport(DateOnly from, DateOnly through, DiaryExportContent mode)
    {
        using var db = Open();
        return TargetCalendarStorage.Preview(db, from, through, mode);
    }

    internal AndroidDiaryFile ReadDiaryTransfer(DateOnly from, DateOnly through, bool includeDailyDetails = false,
        bool includeTargets = false, bool includeDiary = true, bool includeCustomFoods = false, bool includeSavedMeals = false,
        bool includeMealDrafts = false,
        bool includeCalendar = false, bool includeTemplates = false)
    {
        if (from > through)
            throw new ArgumentException("Choose an end date on or after the start date.");

        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: !includeCustomFoods && !includeSavedMeals && !includeMealDrafts &&
            (!includeDailyDetails || !includeDiary));
        var calendar = TargetCalendarStorage.Export(transaction, from, through, includeCalendar, includeTemplates);
        var targets = includeTargets ? DiaryTargetStorage.Read(db, transaction) : null;
        var customFoods = includeCustomFoods ? CustomFoodSyncStorage.Export(transaction, ReadCustomFoodTransfers(transaction)) : [];
        var savedMeals = includeSavedMeals ? SavedMealSyncStorage.Export(transaction, ReadSavedMealTransfers(transaction)) : [];
        var mealDrafts = includeMealDrafts ? MealDraftSyncStorage.Export(transaction, from, through, ReadDraftTransfers(transaction, from, through)) : [];
        if (!includeDiary)
        {
            transaction.Commit();
            return new(from, through, []) { Calendar = calendar, Targets = targets, CustomFoods = customFoods, SavedMeals = savedMeals, MealDrafts = mealDrafts };
        }

        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {DiaryTransferColumns} FROM entries WHERE day BETWEEN $first AND $last ORDER BY day, id;
            """;
        BindDateRange(command, from, through);
        using var rows = command.ExecuteReader();
        var entries = new List<AndroidDiaryFood>();
        while (rows.Read())
        {
            var entry = ReadEntry(rows);
            var id = ReadDiaryLink(rows, 13);
            entries.Add(TransferSnapshot(entry, id, rows.IsDBNull(14) ? null : rows.GetString(14)));
        }
        rows.Close();
        var transfer = new AndroidDiaryFile(from, through, entries.ToArray())
        {
            Water = includeDailyDetails ? ReadWaterTransfer(db, transaction, from, through) : [],
            Notes = includeDailyDetails ? ReadNoteTransfer(db, transaction, from, through) : [],
            Weights = includeDailyDetails ? ReadWeightTransfer(db, transaction, from, through) : [],
            Activities = includeDailyDetails ? ActivityDiaryStorage.Export(transaction, ActivityTable, from, through) : [],
            Calendar = calendar, Targets = targets,
            CustomFoods = customFoods,
            SavedMeals = savedMeals,
            MealDrafts = mealDrafts
        };
        transaction.Commit();
        return transfer;
    }

    private static (string Serving, double Quantity) TransferPortion(DiaryEntry entry) => entry switch
    {
        { Grams: double grams } => ("g", grams),
        { Serving: string label, Quantity: double count } when !string.IsNullOrWhiteSpace(label) => (label, count),
        _ => ("Logged portion", 1d)
    };

    internal PortionFix[] SavedOffers(DiaryEntry entry)
    {
        var (unit, quantity) = TransferPortion(entry);
        return WithReports(storage => storage.Read().Offers(entry.Name, unit, quantity, TransferNutrition(entry.Nutrition)));
    }

    internal static DiaryEntry WithCorrections(DiaryEntry entry, PortionFix[] fixes)
    {
        var updated = fixes.Aggregate(TransferNutrition(entry.Nutrition), (values, fix) => fix.Apply(values));
        var result = WindowsBackup.ToNutrition(updated);
        var details = result.Details;
        return entry with { Nutrition = result with { Details = entry.Nutrition.Details with
        {
            Sodium = details.Sodium,
            SaturatedFat = details.SaturatedFat,
            Cholesterol = details.Cholesterol,
            Fiber = details.Fiber,
            TotalSugars = details.TotalSugars,
            AddedSugars = details.AddedSugars,
            TransFat = details.TransFat,
            Calcium = details.Calcium,
            Potassium = details.Potassium,
            Phosphorus = details.Phosphorus,
            Iron = details.Iron,
            Magnesium = details.Magnesium,
            Zinc = details.Zinc,
            Selenium = details.Selenium,
            VitaminD = details.VitaminD,
            VitaminC = details.VitaminC,
            VitaminB12 = details.VitaminB12,
            TotalFolate = details.TotalFolate,
            Copper = details.Copper,
            Manganese = details.Manganese,
            Corrections = details.Corrections
        } } };
    }

    private static AndroidDiaryFood TransferSnapshot(DiaryEntry entry, Guid id, string? windowsOrigin = null)
    {
        var (serving, quantity) = TransferPortion(entry);
        return new(id, entry.Day, entry.Meal, entry.Name, serving, quantity, TransferNutrition(entry.Nutrition), windowsOrigin);
    }

    private static DiaryTransferNutrition TransferNutrition(Nutrition nutrition)
    {
        var details = nutrition.Details;
        return new(nutrition.Calories, nutrition.Protein, nutrition.Carbs, nutrition.Fat, details.Fiber,
            details.SaturatedFat, details.Cholesterol, details.Sodium, details.TotalSugars, details.Calcium,
            details.AddedSugars, details.Potassium, details.Phosphorus,
            new(details.TransFat, details.VitaminD, details.Iron, details.Magnesium, details.Zinc, details.Selenium)
            {
                VitaminC = details.VitaminC, VitaminB12 = details.VitaminB12, TotalFolate = details.TotalFolate,
                Copper = details.Copper, Manganese = details.Manganese, Corrections = details.Corrections
            });
    }

    private enum WindowsDiaryStatus { Add, AlreadyPresent, Link, Review }

    private sealed record WindowsDiaryItem(BackupEntry Source, WindowsDiaryStatus Status,
        WindowsDiaryChange? Change = null, string? VersionKey = null, long? LinkRow = null);

    private static WindowsDiaryItem[] PlanWindowsDiaryImport(SqliteConnection db, SqliteTransaction transaction,
        IReadOnlyList<BackupEntry> entries, IReadOnlySet<string> history)
    {
        if (entries.Count == 0) return [];
        var keys = entries.Select(entry => entry.TransferId).OfType<Guid>().ToHashSet();
        var matches = new Dictionary<Guid, DiaryEntry>();
        var origins = entries.Select(entry => entry.PriorWindowsOrigin).OfType<string>()
            .GroupBy(origin => origin, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() == 1)
            .Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var legacy = new Dictionary<string, DiaryEntry?>(StringComparer.OrdinalIgnoreCase);
        if (keys.Count > 0)
        {
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT {DiaryTransferColumns} FROM entries;";
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                var id = ReadDiaryLink(rows, 13);
                if (keys.Contains(id))
                {
                    if (!matches.TryAdd(id, ReadEntry(rows)))
                        throw new InvalidDataException("More than one diary entry has the same transfer ID.");
                }
                else if (!rows.IsDBNull(14) && origins.Contains(rows.GetString(14)) && !history.Contains(LinkedDiaryKey(id)))
                {
                    string origin = rows.GetString(14);
                    if (!legacy.TryAdd(origin, ReadEntry(rows)))
                        legacy[origin] = null;
                }
            }
        }
        return entries.Select(PlanEntry).ToArray();

        WindowsDiaryItem PlanEntry(BackupEntry item)
        {
            if (item.TransferId is not Guid id)
                return new(item, history.Contains(item.Fingerprint) ? WindowsDiaryStatus.AlreadyPresent : WindowsDiaryStatus.Add);
            var fromWindows = TransferSnapshot(item.Entry, id);
            string hash = fromWindows.SnapshotFingerprint();
            string versionKey = "diary-version:" + hash;
            long? linkRow = null;
            if (!matches.TryGetValue(id, out var current))
            {
                bool known = history.Contains(LinkedDiaryKey(id));
                string? origin = item.PriorWindowsOrigin;
                if (!known && origin is not null && legacy.TryGetValue(origin, out current) && current is not null)
                    linkRow = current.Id;
                else if (known || origin is not null && history.Contains(origin))
                    return new(item, WindowsDiaryStatus.AlreadyPresent);
                else
                    return new(item, WindowsDiaryStatus.Add, VersionKey: versionKey);
            }
            if (fromWindows == TransferSnapshot(current, id))
                return new(item, linkRow.HasValue ? WindowsDiaryStatus.Link : WindowsDiaryStatus.AlreadyPresent,
                    VersionKey: versionKey, LinkRow: linkRow);
            return history.Contains(versionKey) || history.Contains("keep-android:" + hash)
                ? new(item, WindowsDiaryStatus.AlreadyPresent)
                : new(item, WindowsDiaryStatus.Review, new(id, current, item.Entry), versionKey, linkRow);
        }
    }

    private static string DiaryHistoryKey(BackupEntry item) => item.TransferId is Guid id
        ? LinkedDiaryKey(id) : item.Fingerprint;

    private static string LinkedDiaryKey(Guid id) => $"linked-diary:{id:N}";

    private static DiaryEntry MergeWindowsDiaryChange(WindowsDiaryChange change)
    {
        var android = change.Android;
        var windows = change.Windows;
        var before = TransferPortion(android);
        var after = TransferPortion(windows);
        bool samePortion = before == after;
        bool sameUnit = before.Serving == after.Serving && android.Name == windows.Name;
        bool keepServing = samePortion || (sameUnit && android.Grams.HasValue);
        var merged = windows with
        {
            Id = android.Id,
            Grams = samePortion ? android.Grams : windows.Grams,
            Serving = keepServing ? android.Serving : windows.Serving,
            Quantity = samePortion ? android.Quantity : windows.Quantity
        };
        if (android.Name != windows.Name)
            return merged;

        var details = android.Nutrition.Details;
        // The diary format omits package measurements and oxalate. Measurements
        // describe a single serving, while oxalate belongs to the logged portion.
        double factor = after.Quantity / before.Quantity;
        double? oxalate = windows.Nutrition.Details.Oxalate;
        if (oxalate == null && sameUnit && factor > 0 && details.Oxalate is double amount && double.IsFinite(amount * factor))
            oxalate = amount * factor;
        return merged with
        {
            FoodId = android.FoodId,
            Nutrition = windows.Nutrition with
            {
                Details = windows.Nutrition.Details with
                {
                    ProductSource = details.ProductSource, CustomFoodId = details.CustomFoodId, RecipeId = details.RecipeId,
                    CatalogSource = details.CatalogSource, CatalogCategory = details.CatalogCategory,
                    CatalogDrink = details.CatalogDrink, Ingredients = details.Ingredients,
                    ServingMeasurements = sameUnit ? details.ServingMeasurements : null,
                    Oxalate = oxalate,
                    VitaminC = windows.Nutrition.Details.VitaminC ?? (samePortion ? details.VitaminC : null),
                    VitaminB12 = windows.Nutrition.Details.VitaminB12 ?? (samePortion ? details.VitaminB12 : null),
                    TotalFolate = windows.Nutrition.Details.TotalFolate ?? (samePortion ? details.TotalFolate : null),
                    Copper = windows.Nutrition.Details.Copper ?? (samePortion ? details.Copper : null),
                    Manganese = windows.Nutrition.Details.Manganese ?? (samePortion ? details.Manganese : null)
                }
            }
        };
    }
}
