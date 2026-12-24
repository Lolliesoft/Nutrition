using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record BackupEntry(string Fingerprint, DiaryEntry Entry, Guid? TransferId = null)
{
    internal string? Origin { get; init; } = Fingerprint;
    internal string? PriorWindowsOrigin { get; init; }
}
internal sealed record BackupRecord<T>(string Fingerprint, T Record);
internal sealed record WindowsDiaryChange(Guid TransferId, DiaryEntry Android, DiaryEntry Windows);
internal sealed record WindowsDiaryChoice(WindowsDiaryChange Change, bool UseWindows);

internal sealed class DiaryReviewRequiredException() : Exception("Review the diary differences again before importing.");

internal sealed class WindowsBackup(IReadOnlyList<BackupEntry> entries, DiaryTargets targets) : IDisposable
{
    internal IReadOnlyList<BackupEntry> Entries { get; } = entries;
    internal DiaryTargets Targets { get; } = targets;
    internal IReadOnlyList<BackupRecord<HealthLabResult>> Labs { get; init; } = [];
    internal IReadOnlyList<BackupRecord<MedicationChange>> MedicationNotes { get; init; } = [];
    internal IReadOnlyList<BackupRecord<HealthDocument>> Documents { get; init; } = [];
    internal IReadOnlyList<DiaryTransferWater> Water { get; init; } = [];
    internal IReadOnlyList<DiaryTransferNote> Notes { get; init; } = [];
    internal IReadOnlyList<DiaryTransferWeight> Weights { get; init; } = [];
    internal IReadOnlyList<DiaryTransferActivity> Activities { get; init; } = [];
    internal DiaryTransferTargets? TransferTargets { get; init; }
    internal IReadOnlyList<CustomFoodTransfer> CustomFoods { get; init; } = [];
    internal IReadOnlyList<SavedMealTransfer> SavedMeals { get; init; } = [];
    internal IReadOnlyList<MealDraftTransfer> MealDrafts { get; init; } = [];
    internal ScheduledTarget[] Calendar { get; init; } = [];
    internal bool HasUndatedContents => Calendar.Length > 0 || TransferTargets is not null || CustomFoods.Count > 0 || SavedMeals.Count > 0;
    internal DirectoryInfo? DocumentWorkspace { get; init; }
    internal DateOnly? FirstDay => DetailDays.Append(Entries.FirstOrDefault()?.Entry.Day).Min();
    internal DateOnly? LastDay => DetailDays.Append(Entries.LastOrDefault()?.Entry.Day).Max();
    private IEnumerable<DateOnly?> DetailDays => Water.Select(item => (DateOnly?)item.Day)
        .Concat(Notes.Select(note => (DateOnly?)note.Day))
        .Concat(Weights.Select(weight => (DateOnly?)weight.Day))
        .Concat(Activities.Select(activity => (DateOnly?)activity.Day));

    internal static WindowsBackup FromDiaryTransfer(AndroidDiaryFile diary) =>
        new(diary.Entries.OrderBy(food => food.Day).Select(ToBackupEntry).ToArray(), default)
        {
            Water = diary.Water, Notes = diary.Notes, Weights = diary.Weights, Activities = diary.Activities, TransferTargets = diary.Targets,
            CustomFoods = diary.CustomFoods, SavedMeals = diary.SavedMeals, MealDrafts = diary.MealDrafts, Calendar = diary.Calendar
        };

    private static BackupEntry ToBackupEntry(AndroidDiaryFood food)
    {
        bool grams = food.Serving == "g";
        var entry = new DiaryEntry(0, food.Day, food.Meal, food.Name, grams ? food.Quantity : null, null, ToNutrition(food.Nutrition))
        {
            Serving = grams ? null : food.Serving, Quantity = grams ? null : food.Quantity
        };
        string? origin = food.WindowsOrigin?.ToUpperInvariant();
        return new(origin ?? food.SnapshotFingerprint(), entry, food.Id)
        {
            Origin = origin, PriorWindowsOrigin = origin
        };
    }

    internal static Nutrition ToNutrition(DiaryTransferNutrition value) => new(value.Calories, value.Protein, value.Carbs, value.Fat)
    {
        Details = new NutritionDetails(value.SaturatedFat, value.Additional.TransFat, value.Cholesterol, value.Sodium,
            value.Fiber, value.TotalSugars, value.AddedSugars, value.Additional.VitaminD, value.Calcium,
            value.Additional.Iron, value.Potassium, value.Phosphorus, value.Additional.Magnesium,
            value.Additional.Zinc, value.Additional.Selenium)
    {
        VitaminC = value.Additional.VitaminC,
        VitaminB12 = value.Additional.VitaminB12,
        TotalFolate = value.Additional.TotalFolate,
        Copper = value.Additional.Copper,
        Manganese = value.Additional.Manganese,
        Corrections = value.Additional.Corrections
    }
    };

    internal SqliteConnection OpenDocumentSource() => WindowsBackupReader.OpenSnapshot(
        Path.Combine(DocumentWorkspace!.FullName, WindowsBackupReader.DatabaseName));

    public void Dispose()
    {
        if (DocumentWorkspace is not null)
            PreparedAndroidBackup.DeleteWorkspace(DocumentWorkspace);
    }
}

[Flags]
internal enum WindowsImportSections
{
    Diary = 1, Labs = 2, MedicationNotes = 4, Documents = 8,
    Water = 16,
    Notes = 32,
    Weights = 64,
    Activities = 128,
    DailyTargets = 256,
    CustomFoods = 512,
    SavedMeals = 1024,
    MealDrafts = 2048,
    Calendar = 4096,
    All = Diary | Labs | MedicationNotes | Documents | Water | Notes | Weights | Activities | DailyTargets | CustomFoods | SavedMeals | MealDrafts | Calendar
}

internal readonly record struct ImportCounts(int Added, int Skipped)
{
    internal int Total => Added + Skipped;
}

internal sealed record ImportPreview(int NewEntries, int AlreadyImported, DiaryTargets CurrentTargets)
{
    internal IReadOnlyList<WindowsDiaryChange> DiaryChanges { get; init; } = [];
    internal IReadOnlyList<WaterDiaryChange> WaterChanges { get; init; } = [];
    internal IReadOnlyList<DiaryNoteChange> NoteChanges { get; init; } = [];
    internal IReadOnlyList<WeightDiaryChange> WeightChanges { get; init; } = [];
    internal IReadOnlyList<ActivityDiaryChange> ActivityChanges { get; init; } = [];
    internal IReadOnlyList<TargetDiaryChange> TargetChanges { get; init; } = [];
    internal IReadOnlyList<CustomFoodChange> CustomFoodChanges { get; init; } = [];
    internal IReadOnlyList<SavedMealChange> SavedMealChanges { get; init; } = [];
    internal IReadOnlyList<MealDraftChange> MealDraftChanges { get; init; } = [];
    internal CalendarDifference[] CalendarChanges { get; init; } = [];
    internal int EntriesToLink { get; init; }
    internal ImportCounts Labs { get; init; }
    internal ImportCounts MedicationNotes { get; init; }
    internal ImportCounts Documents { get; init; }
}

internal sealed record ImportResult(int AddedEntries, int AlreadyImported, bool AppliedTargets, DateOnly? LatestAddedDay)
{
    internal int LinkedEntries { get; init; }
    internal int UpdatedEntries { get; init; }
    internal int KeptAndroid { get; init; }
    internal DateOnly? LatestUpdatedDay { get; init; }
    internal int WaterUpdated { get; init; }
    internal int WaterKept { get; init; }
    internal DateOnly? LatestWaterDay { get; init; }
    internal int NotesUpdated { get; init; }
    internal int NotesKept { get; init; }
    internal DateOnly? LatestNoteDay { get; init; }
    internal int WeightsUpdated { get; init; }
    internal int WeightsKept { get; init; }
    internal DateOnly? LatestWeightDay { get; init; }
    internal int ActivitiesUpdated { get; init; }
    internal int ActivitiesKept { get; init; }
    internal int TargetsUpdated { get; init; }
    internal int TargetsKept { get; init; }
    internal CustomFoodImportCounts CustomFoods { get; init; }
    internal SavedMealImportCounts SavedMeals { get; init; }
    internal CalendarResult Calendar { get; init; }
    internal MealDraftImportCounts MealDrafts { get; init; }
    internal DateOnly? LatestActivityDay { get; init; }
    internal DateOnly? LatestDiaryDay => new[] { LatestAddedDay, LatestUpdatedDay, LatestWaterDay, LatestNoteDay, LatestWeightDay, LatestActivityDay }.Max();
    internal ImportCounts Labs { get; init; }
    internal ImportCounts MedicationNotes { get; init; }
    internal ImportCounts Documents { get; init; }
}

internal static class WindowsBackupReader
{
    internal const string DatabaseName = "diary.sqlite";
    internal const string DocumentsTable = "medical_documents";

    internal static WindowsBackup Read(Stream selectedArchive, string cacheDirectory)
    {
        string workingPath = Path.Combine(cacheDirectory, $"windows-backup-{Guid.NewGuid():N}");
        var working = Directory.CreateDirectory(workingPath);
        string databasePath = Path.Combine(workingPath, DatabaseName);
        bool keepWorkspace = false;
        try
        {
            using (var database = new FileStream(databasePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                BackupInput.Extract(selectedArchive, database, workingPath, android: false);
            }
            var backup = ReadDiary(databasePath, working);
            keepWorkspace = backup.DocumentWorkspace is not null;
            return backup;
        }
        finally
        {
            if (!keepWorkspace)
                PreparedAndroidBackup.DeleteWorkspace(working);
        }
    }

    internal static SqliteConnection OpenSnapshot(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        try
        {
            db.Open();
            using var pragma = db.CreateCommand();
            pragma.CommandText = "PRAGMA trusted_schema=OFF;";
            pragma.ExecuteNonQuery();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static WindowsBackup ReadDiary(string path, DirectoryInfo workspace)
    {
        using var db = OpenSnapshot(path);
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA quick_check(1);";
        if (!Equals(command.ExecuteScalar(), "ok"))
            throw new InvalidDataException("The diary database in this backup is damaged.");

        command.CommandText = """
            SELECT name FROM pragma_table_list WHERE schema = 'main' AND type = 'table';
            """;
        var tables = new HashSet<string>(StringComparer.Ordinal);
        using (var rows = command.ExecuteReader())
            while (rows.Read()) tables.Add(rows.GetString(0));
        if (!tables.Contains("entries") || !tables.Contains("settings"))
            throw new InvalidDataException("This backup is missing its food diary or target settings.");

        var entries = ReadEntries(command, tables.Contains("android_diary_imports"));
        var labs = tables.Contains("lab_results") ? ReadLabs(command) : [];
        var notes = tables.Contains("medication_changes") ? ReadMedicationNotes(command) : [];
        var documents = tables.Contains(DocumentsTable) ? ReadDocuments(command) : [];
        return new WindowsBackup(entries, DiaryTargets.Read(db))
        {
            Labs = labs,
            MedicationNotes = notes,
            Documents = documents,
            DocumentWorkspace = documents.Count > 0 ? workspace : null
        };
    }

    private static List<BackupEntry> ReadEntries(SqliteCommand command, bool hasImportLedger)
    {
        var fields = ReadColumns(command, "entries");
        var linkFields = hasImportLedger ? ReadColumns(command, "android_diary_imports") : [];
        // Early ledgers only tracked transfer_id, before a Windows row could be linked back.
        if (hasImportLedger && !linkFields.Contains("transfer_id"))
            throw new InvalidDataException("The Windows backup is missing its diary transfer IDs.");
        bool hasLinks = linkFields.Contains("entry_id");
        bool hasExportOrigins = hasLinks && linkFields.Contains("export_origin");
        string[] optionalNutrition = ["satfat", "cholesterol", "sodium", "fiber", "sugar", "added_sugars", "calcium",
            "potassium", "phosphorus", "additional_nutrients"];
        string projection = string.Join(", ", optionalNutrition.Select(name => fields.Contains(name) ? $"e.{name}" : "NULL"));
        command.CommandText = $"""
            SELECT e.id, e.day, e.meal, e.name, e.serving, e.quantity, e.calories, e.protein, e.carbs, e.fat,
                   {projection}, {(hasLinks ? "link.transfer_id" : "NULL")}, {(hasExportOrigins ? "link.export_origin" : "NULL")},
                   {(hasLinks ? "link.entry_id" : "NULL")}
            FROM main.entries AS e
            {(hasLinks ? "LEFT JOIN main.android_diary_imports AS link ON e.id = link.entry_id" : "")}
            ORDER BY e.day, e.id;
            """;
        var entries = new List<BackupEntry>();
        var linkedIds = new HashSet<Guid>();
        long? previousRow = null;
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                if (Enumerable.Range(0, 6).Any(rows.IsDBNull))
                    throw new InvalidDataException("A diary entry is missing a required field.");

                string dayKey = rows.GetString(1);
                double quantity = rows.GetDouble(5);
                if (!DateOnly.TryParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
                    !double.IsFinite(quantity) || quantity <= 0)
                    throw new InvalidDataException("A diary entry has an invalid date or serving quantity.");

                // Rows from the same Windows entry are adjacent in the join.
                // A damaged ledger must not turn one portion into two on Android.
                var rowId = rows.GetInt64(0);
                if (previousRow == rowId || (!rows.IsDBNull(22) && rows.IsDBNull(20)))
                    throw new InvalidDataException("The Windows backup has an invalid or repeated diary link.");
                previousRow = rowId;
                Guid? transferId = null;
                if (!rows.IsDBNull(20))
                {
                    if (rows.GetValue(20) is not string { Length: 32 } id || !Guid.TryParseExact(id, "N", out var parsed) ||
                        parsed == Guid.Empty || !linkedIds.Add(parsed))
                        throw new InvalidDataException("The Windows backup has an invalid or repeated diary link.");
                    transferId = parsed;
                }

                var additional = ReadAdditionalNutrition(rows, 19);
                var nutrition = new Nutrition(Amount(rows, 6), Amount(rows, 7), Amount(rows, 8), Amount(rows, 9))
                {
                    Details = new NutritionDetails(Amount(rows, 10), additional.TransFat, Amount(rows, 11), Amount(rows, 12),
                        Amount(rows, 13), Amount(rows, 14), Amount(rows, 15), additional.VitaminD, Amount(rows, 16),
                        additional.Iron, Amount(rows, 17), Amount(rows, 18), additional.Magnesium, additional.Zinc, additional.Selenium)
                {
                    VitaminC = additional.VitaminC,
                    VitaminB12 = additional.VitaminB12,
                    TotalFolate = additional.TotalFolate,
                    Copper = additional.Copper,
                    Manganese = additional.Manganese,
                    Corrections = additional.Corrections
                }
                };
                string serving = rows.GetString(4);
                bool byGrams = transferId.HasValue && serving == "g";
                var entry = new DiaryEntry(0, day, rows.GetString(2), rows.GetString(3), byGrams ? quantity : null, null, nutrition)
                {
                    Serving = byGrams ? null : serving,
                    Quantity = byGrams ? null : quantity
                };
                var key = new DiaryEntryKey(day, entry.Meal, entry.Name, serving, quantity,
                    nutrition.Calories, nutrition.Protein, nutrition.Carbs, nutrition.Fat);
                string? exportOrigin = rows.IsDBNull(21) ? null : rows.GetString(21);
                if (exportOrigin is not null && (!transferId.HasValue || !AndroidDiaryFile.IsWindowsFingerprint(exportOrigin)))
                    throw new InvalidDataException("The Windows backup has an invalid diary origin.");
                entries.Add(new BackupEntry(key.WindowsFingerprint(rowId), entry, transferId)
                    { PriorWindowsOrigin = exportOrigin?.ToUpperInvariant() });
            }
        }
        return entries;
    }

    private static AdditionalDiaryNutrients ReadAdditionalNutrition(SqliteDataReader rows, int column)
    {
        if (rows.IsDBNull(column))
            return default;
        try
        {
            var nutrition = JsonSerializer.Deserialize(rows.GetString(column), DiaryJsonContext.Default.AdditionalDiaryNutrients);
            if (nutrition.IsFinite)
                return nutrition;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("A diary entry has unreadable additional nutrients.", error);
        }
        throw new InvalidDataException("A diary entry contains an invalid nutrient amount.");
    }

    private static HashSet<string> ReadColumns(SqliteCommand command, string table)
    {
        command.CommandText = "SELECT name FROM pragma_table_info($table, 'main');";
        command.Parameters.AddWithValue("$table", table);
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var rows = command.ExecuteReader())
            while (rows.Read()) columns.Add(rows.GetString(0));
        command.Parameters.Clear();
        return columns;
    }

    private static List<BackupRecord<HealthLabResult>> ReadLabs(SqliteCommand command)
    {
        var columns = ReadColumns(command, "lab_results");
        string source = columns.Contains("source") ? "source" : "''";
        string separator = columns.Contains("decimal_separator") ? "decimal_separator" : "''";
        string critical = columns.Contains("reported_critical") ? "reported_critical" : "0";
        command.CommandText = $"""
            SELECT id, day, test_name, result, unit, reference_range, {source}, {separator}, {critical}
            FROM main.lab_results ORDER BY id;
            """;
        var results = new List<BackupRecord<HealthLabResult>>();
        using var labs = command.ExecuteReader();
        while (labs.Read())
        {
            if (Enumerable.Range(1, 7).Any(col => labs.GetValue(col) is not string) ||
                labs.GetValue(0) is not (long and > 0) || labs.GetValue(8) is not (long and (0 or 1)))
                throw new InvalidDataException("The backup contains an unreadable lab result.");
            var item = new HealthLabResult(labs.GetInt64(0), HealthDate(labs.GetString(1)), labs.GetString(2),
                labs.GetString(3), labs.GetString(4), labs.GetString(5), labs.GetString(6))
            {
                DecimalSeparator = labs.GetString(7),
                ReportedCritical = labs.GetBoolean(8)
            };
            if (!item.HasValidFields)
                throw new InvalidDataException("The backup contains an unreadable lab result.");
            results.Add(new(Fingerprint(writer =>
            {
                WriteHealthKey(writer, "lab", item.Id, item.Day);
                writer.Write(item.Test);
                writer.Write(item.Result);
                writer.Write(item.Unit);
                writer.Write(item.ReferenceRange);
                writer.Write(item.Source);
                writer.Write(item.DecimalSeparator);
                writer.Write(item.ReportedCritical);
            }), item));
        }
        return results;
    }

    private static List<BackupRecord<MedicationChange>> ReadMedicationNotes(SqliteCommand command)
    {
        command.CommandText = "SELECT id, day, note FROM main.medication_changes ORDER BY id;";
        var notes = new List<BackupRecord<MedicationChange>>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not long id || id <= 0 || rows.GetValue(1) is not string day ||
                rows.GetValue(2) is not string note || string.IsNullOrWhiteSpace(note) || note.Length > DiaryStore.MaxNoteLength)
                throw new InvalidDataException("The backup contains an unreadable medication note.");
            var item = new MedicationChange(id, HealthDate(day), "Medication note", MedicationChangeKind.Noted, note);
            notes.Add(new(Fingerprint(writer =>
            {
                WriteHealthKey(writer, "medication", id, item.Day);
                writer.Write(note);
            }), item));
        }
        return notes;
    }

    private static List<BackupRecord<HealthDocument>> ReadDocuments(SqliteCommand command)
    {
        command.CommandText = $"""
            SELECT id, day, title, file_name, length(contents), typeof(contents) FROM main.{DocumentsTable} ORDER BY id;
            """;
        var documents = new List<BackupRecord<HealthDocument>>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not long id || id <= 0 || rows.GetValue(1) is not string day ||
                rows.GetValue(2) is not string title || string.IsNullOrWhiteSpace(title) || title.Length > HealthDocument.TitleLimit ||
                rows.GetValue(3) is not string name || rows.GetValue(4) is not long bytes ||
                bytes is < 1 or > HealthDocument.MaxBytes || rows.GetString(5) != "blob")
                throw new InvalidDataException("The backup contains an unreadable health document.");
            var item = new HealthDocument(id, HealthDate(day), title, HealthDocument.SafeFileName(name),
                "application/octet-stream", bytes);
            using var contents = new SqliteBlob(command.Connection!, DocumentsTable, "contents", id, readOnly: true);
            byte[] hash = SHA256.HashData(contents);
            documents.Add(new(Fingerprint(writer =>
            {
                WriteHealthKey(writer, "document", id, item.Day);
                writer.Write(title);
                writer.Write(name);
                writer.Write(hash);
            }), item));
        }
        return documents;
    }

    private static DateOnly HealthDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw new InvalidDataException("The backup contains an invalid health record date.");

    private static void WriteHealthKey(BinaryWriter writer, string type, long id, DateOnly day)
    {
        writer.Write(type);
        writer.Write(id);
        writer.Write(day.DayNumber);
    }

    private static double? Amount(SqliteDataReader rows, int column)
    {
        if (rows.IsDBNull(column))
            return null;
        var value = rows.GetDouble(column);
        if (!double.IsFinite(value))
            throw new InvalidDataException("A diary entry has an invalid nutrient amount.");
        return value;
    }

    private static string Fingerprint(Action<BinaryWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
            write(writer);
        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
    }

}
