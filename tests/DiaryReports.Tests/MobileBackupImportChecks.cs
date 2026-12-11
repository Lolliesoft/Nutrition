using System.IO.Compression;
using System.Globalization;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

internal static class MobileBackupImportChecks
{
    internal static void Run()
    {
        var workspace = Directory.CreateTempSubdirectory("CalorieContext-mobile-import-");
        try
        {
            CheckWindowsImport(workspace);
            CheckWindowsHealthImport(workspace.CreateSubdirectory("health"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            workspace.Delete(recursive: true);
        }
    }

    private static void CheckWindowsHealthImport(DirectoryInfo workspace)
    {
        string desktop = Path.Combine(workspace.FullName, "windows.sqlite");
        string mobile = Path.Combine(workspace.FullName, "android.sqlite");
        string cache = workspace.CreateSubdirectory("cache").FullName;
        string archive = Path.Combine(workspace.FullName, "windows.zip");
        var day = new DateOnly(2026, 12, 3);
        byte[] pdf = [0x25, 0x50, 0x44, 0x46, 0, 0xFE];
        Execute(desktop, """
            CREATE TABLE entries (id INTEGER PRIMARY KEY, day TEXT, meal TEXT, name TEXT,
                serving TEXT, quantity REAL, calories REAL, protein REAL, carbs REAL, fat REAL);
            CREATE TABLE settings (key TEXT PRIMARY KEY, value REAL);
            CREATE TABLE health_calendar_connections (provider INTEGER PRIMARY KEY, credentials BLOB);
            CREATE TABLE health_calendar_pending_signin (provider INTEGER PRIMARY KEY);
            CREATE TABLE lab_results (id INTEGER PRIMARY KEY, day TEXT NOT NULL, test_name TEXT NOT NULL, result TEXT NOT NULL,
                unit TEXT NOT NULL, reference_range TEXT NOT NULL, source TEXT NOT NULL,
                decimal_separator TEXT NOT NULL, reported_critical INTEGER NOT NULL);
            CREATE TABLE medication_changes (id INTEGER PRIMARY KEY, day TEXT NOT NULL, note TEXT NOT NULL);
            CREATE TABLE medical_documents (id INTEGER PRIMARY KEY, day TEXT NOT NULL, title TEXT NOT NULL,
                file_name TEXT NOT NULL, contents BLOB NOT NULL);
            INSERT INTO lab_results VALUES
                (1, '2026-12-02', 'Windows test', '2,5', 'µg/L', '1–3', 'Windows lab', ',', 0),
                (2, '2026-12-03', 'Windows test', '3,5', 'µg/L', '1–3', 'Windows lab', ',', 1),
                (3, '2026-12-03', 'Another test', '<0.5', 'µg/L', '', 'Windows lab', '.', 0);
            INSERT INTO medication_changes VALUES (1, '2026-12-03', 'Original Windows note. Keep wording and date.');
            INSERT INTO medical_documents VALUES (1, '2026-12-03', 'Original lab PDF', 'lab-result.pdf', X'2550444600FE');
            """);
        new DiaryBackup(desktop).Create(archive);
        var diary = new DiaryStore(mobile);
        var native = new HealthLabResult(0, day, "Android test", "5", "mg/L", "2-6", "Android lab");
        long nativeId = diary.SaveLabResult(native);

        using (var backup = ReadBackup(archive, cache))
        {
            var preview = diary.PreviewImport(backup);
            Require(preview.NewEntries == 0 && preview.Labs == new ImportCounts(3, 0) &&
                preview.MedicationNotes == new ImportCounts(1, 0) && preview.Documents == new ImportCounts(1, 0),
                "A Windows health-only backup can be previewed.");
            Execute(mobile, """
                CREATE TRIGGER reject_document BEFORE INSERT ON health_documents
                    BEGIN SELECT RAISE(ABORT, 'Test write failure'); END;
                """);
            try
            {
                diary.Import(backup, false, WindowsImportSections.All);
                throw new InvalidOperationException("The failing health import should report a write error.");
            }
            catch (SqliteException) { }
            Require(diary.PreviewImport(backup) == preview && diary.ReadLabResults().Single().Id == nativeId &&
                diary.ReadMedicationChanges().Count == 0 && diary.ReadHealthDocuments().Count == 0,
                "A failed attachment write rolls back health rows and import history.");
            Execute(mobile, "DROP TRIGGER reject_document;");

            var labOnly = diary.Import(backup, false, WindowsImportSections.Labs);
            Require(labOnly.Labs == new ImportCounts(3, 0) && diary.ReadMedicationChanges().Count == 0 &&
                diary.ReadHealthDocuments().Count == 0, "Only selected health sections are imported.");
            var labs = diary.ReadLabResults();
            var critical = labs.Single(row => row.ReportedCritical);
            Require(critical.Day == day && critical.Result == "3,5" && critical.Unit == "µg/L" &&
                critical.ReferenceRange == "1–3" && critical.Source == "Windows lab",
                "Lab dates, decimal and unit text, reference ranges, source and flags are preserved.");
            var series = LabSeries.Group(labs).Single(series => series.Test == "Windows test");
            Require(series.InRange(day.AddDays(-1), day, CultureInfo.GetCultureInfo("en-US")).Readings
                .Select(reading => reading.Value).SequenceEqual(new[] { 3.5, 2.5 }),
                "The imported decimal separator is used in trends.");
            diary.SaveLabResult(critical with { Source = "Edited on Android" }, critical);
            var imported = diary.Import(backup, false, WindowsImportSections.All);
            Require(imported.Labs == new ImportCounts(0, 3) && imported.MedicationNotes == new ImportCounts(1, 0) &&
                imported.Documents == new ImportCounts(1, 0) && diary.ReadLabResults().Any(row => row.Source == "Edited on Android"),
                "Importing the same backup keeps edited records and adds previously excluded sections.");

            var originalDocument = diary.ReadHealthDocuments().Single();
            var originalNote = diary.ReadMedicationChanges().Single();
            Require(originalNote.Day == day && originalNote.Kind == MedicationChangeKind.Noted &&
                originalNote.Notes == "Original Windows note. Keep wording and date.",
                "Windows medication notes retain their dates and wording without an inferred action.");
            using var androidZip = new MemoryStream();
            diary.ExportBackup(androidZip, cache, DateTimeOffset.UnixEpoch);
            androidZip.Position = 0;
            using var androidBackup = DiaryStore.PrepareAndroidBackup(androidZip, cache);
            var restored = new DiaryStore(Path.Combine(workspace.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(androidBackup, cache, saveRecovery: null);
            using var restoredPdf = new MemoryStream();
            restored.CopyHealthDocument(restored.ReadHealthDocuments().Single(), restoredPdf);
            Require(restored.ReadLabResults().SequenceEqual(diary.ReadLabResults()) &&
                restored.ReadMedicationChanges().Single() == originalNote &&
                restored.ReadHealthDocuments().Single() == originalDocument && restoredPdf.ToArray().SequenceEqual(pdf) &&
                restored.PreviewImport(backup).Documents == new ImportCounts(0, 1),
                "The Android ZIP restores imported records, the original file, and duplicate tracking.");
            var report = HealthLabReport.Create(day.AddDays(-1), day, new HashSet<string> { "Windows test" }, true,
                restored.ReadLabResults(), restored.ReadMedicationChanges());
            Require(report.Results.Count == 2 && report.Results[0].ReportedCritical && report.Changes.Single() == originalNote,
                "Restored Windows records can be used in the lab report.");
        }
        Require(!Directory.EnumerateFileSystemEntries(cache).Any(), "The staged attachment database is removed.");
        Console.WriteLine("Windows health import passed for section selection, rollback, duplicate tracking, trends, and Android backup and restore.");
    }

    private static void CheckWindowsImport(DirectoryInfo workspace)
    {
        string desktop = Path.Combine(workspace.CreateSubdirectory("windows").FullName, "diary.sqlite");
        string mobile = Path.Combine(workspace.FullName, "mobile.sqlite");
        string cache = workspace.CreateSubdirectory("cache").FullName;
        string archive = Path.Combine(workspace.FullName, "backup.zip");
        var firstDay = new DateOnly(2026, 11, 24);
        var lastDay = new DateOnly(2026, 12, 3);

        Execute(desktop, """
            CREATE TABLE entries (id INTEGER PRIMARY KEY, day TEXT NOT NULL, meal TEXT NOT NULL, name TEXT NOT NULL,
                serving TEXT NOT NULL, quantity REAL NOT NULL CHECK(quantity > 0), calories REAL, protein REAL,
                carbs REAL, fat REAL);
            CREATE TABLE settings (key TEXT PRIMARY KEY, value REAL NOT NULL);
            INSERT INTO entries VALUES
                (24, '2026-11-24', 'After workout', 'Soup', '1 cup', 0.5, NULL, 0, NULL, 3.5),
                (25, '2026-11-24', 'After workout', 'Soup', '1 cup', 0.5, NULL, 0, NULL, 3.5),
                (26, '2026-12-03', 'Breakfast', 'Rolled oats', '30 g', 1.5, 171, 5.9, 30.5, 3.1);
            INSERT INTO settings VALUES
                ('calorie_target', 2000), ('protein_target', 120), ('carb_target', 245), ('fat_target', 60),
                ('fiber_target', 30);
            CREATE TABLE health_calendar_connections (provider INTEGER PRIMARY KEY, credentials BLOB);
            CREATE TABLE health_calendar_pending_signin (provider INTEGER PRIMARY KEY);
            """);
        var windows = new DiaryBackup(desktop);
        windows.Create(archive);

        Execute(mobile, """
            CREATE TABLE entries (id INTEGER PRIMARY KEY AUTOINCREMENT, day TEXT NOT NULL, meal TEXT NOT NULL,
                name TEXT NOT NULL, grams REAL, food_id INTEGER, calories REAL NOT NULL, protein REAL, carbs REAL, fat REAL);
            CREATE INDEX entries_day ON entries(day);
            INSERT INTO entries VALUES (7, '2026-12-03', 'Dinner', 'Android-only dinner', 150, 42, 160, 10, 2, 8);
            INSERT INTO entries (id, day, meal, name, calories) VALUES (200, '2026-12-03', 'Lunch', 'Deleted', 0);
            DELETE FROM entries WHERE id = 200;
            """);
        var store = new DiaryStore(mobile);
        var backup = ReadBackup(archive, cache);
        Require(backup.FirstDay == firstDay && backup.LastDay == lastDay, "The preview retains the Windows date range.");
        Require(store.PreviewImport(backup) == new ImportPreview(3, 0, default), "Preview counts three Windows entries.");
        var original = store.ReadDay(lastDay).Single();
        Require(original.Id == 7 && original.FoodId == 42 && original.Grams == 150 && original.Nutrition.Calories == 160,
            "Upgrading the existing Android diary retains the original catalog entry.");

        Execute(mobile, """
            CREATE TRIGGER reject_import BEFORE INSERT ON entries WHEN NEW.name = 'Rolled oats'
                BEGIN SELECT RAISE(ABORT, 'Test write failure'); END;
            """);
        try
        {
            store.Import(backup, useTargets: true);
            throw new InvalidOperationException("The failing import should report a write error.");
        }
        catch (SqliteException) { }
        Require(store.ReadDay(firstDay).Count == 0 && store.ReadDay(lastDay).Single() == original
            && store.PreviewImport(backup) == new ImportPreview(3, 0, default),
            "A failed import rolls back additions, duplicate tracking, and targets.");
        Execute(mobile, "DROP TRIGGER reject_import;");

        Require(store.Import(backup, useTargets: false) == new ImportResult(3, 0, false, lastDay),
            "Import adds the three entries and reports the latest added day.");
        var soups = store.ReadDay(firstDay);
        Require(soups.Count == 2 && soups.All(soup => soup.Id > 200 && soup.Meal == "After workout"
            && soup.Serving == "1 cup" && soup.Quantity == 0.5 && soup.Nutrition == new Nutrition(null, 0, null, 3.5)),
            "Identical foods logged twice remain separate, with their portions and unknown values intact.");
        Require(Nutrition.Total(soups) == new Nutrition(null, 0, null, 7), "Unknown energy and carbs remain unknown in daily totals.");
        Require(store.ReadDay(lastDay).Count == 2 && !store.ReadTargets().HasValues, "Android food and existing target choices are retained.");

        var reopened = new DiaryStore(mobile);
        Require(reopened.PreviewImport(backup) == new ImportPreview(0, 3, default), "The duplicate check survives reopening.");
        Require(reopened.Import(backup, useTargets: true) == new ImportResult(0, 3, true, null)
            && reopened.ReadTargets() == new DiaryTargets(2000, 120, 245, 60),
            "A reimport can apply the four selected targets without adding food twice.");
        Require(reopened.Import(backup, useTargets: true) == new ImportResult(0, 3, false, null),
            "Repeating the complete import leaves both food and targets as they are.");

        reopened.Save(soups[0] with { Name = "Soup (edited on Android)" });
        reopened.Delete(soups[1]);
        Execute(desktop, "INSERT INTO entries VALUES (27, '2026-12-04', 'Lunch', 'Salad', '1 bowl', 1, 145, 4, 12, 6);");
        windows.Create(archive);
        var newer = ReadBackup(archive, cache);
        Require(reopened.PreviewImport(newer).NewEntries == 1, "A later Windows backup recognizes previously imported rows.");
        Require(reopened.Import(newer, useTargets: false) == new ImportResult(1, 3, false, new DateOnly(2026, 12, 4)),
            "A later import preserves Android edits and deletions.");
        Require(reopened.ReadDay(firstDay).Single() == soups[0] with { Name = "Soup (edited on Android)" },
            "Edits to imported entries retain serving details and unknown nutrients.");

        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        using (var data = zip.GetEntry("diary.sqlite")!.Open())
        {
            data.Position = data.Length - 1;
            int last = data.ReadByte();
            data.Position--;
            data.WriteByte((byte)(last ^ 1));
        }
        try
        {
            ReadBackup(archive, cache);
            throw new InvalidOperationException("The Android reader accepted a backup with an altered database.");
        }
        catch (InvalidDataException) { }
        Require(!Directory.EnumerateFileSystemEntries(cache).Any(), "Backup scratch data is removed after success and failure.");
    }

    private static WindowsBackup ReadBackup(string path, string cache)
    {
        using var stream = File.OpenRead(path);
        return WindowsBackupReader.Read(stream, cache);
    }

    private static void Execute(string database, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
