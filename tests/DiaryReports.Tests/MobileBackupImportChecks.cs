using System.IO.Compression;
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
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            workspace.Delete(recursive: true);
        }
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
