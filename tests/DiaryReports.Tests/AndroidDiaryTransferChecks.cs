using System.Text.Json.Nodes;
using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;
using MobileEntry = CalorieContext.Mobile.DiaryEntry;

internal static class AndroidDiaryTransferChecks
{
    internal static void Run()
    {
        var workspace = Directory.CreateTempSubdirectory("cc-diary-transfer-");
        try
        {
            CheckTransfer(workspace.FullName);
            CheckReturn(workspace.FullName);
            CheckLegacyLink(workspace.FullName);
            CheckWindowsReview(workspace.FullName);
        }
        finally { SqliteConnection.ClearAllPools(); workspace.Delete(recursive: true); }
        Console.WriteLine("Android and Windows diary transfer checks passed for edits, duplicate tracking, older links, and backup restoration.");
    }

    private static void CheckTransfer(string directory)
    {
        var start = new DateOnly(2026, 12, 3);
        var end = start.AddDays(1);
        string source = Path.Combine(directory, "android.sqlite");
        string destination = Path.Combine(directory, "windows.sqlite");
        string exportPath = Path.Combine(directory, "transfer.json");
        var diary = new DiaryStore(source);
        var banana = new MobileEntry(0, start, "Breakfast", "Bananas, raw", 125, 173944, new(111.25, 1.36, 28.55, 0.413)
        {
            Details = new(SaturatedFat: 0.14, TransFat: 0, Cholesterol: 0, Sodium: 1.25, Fiber: 3.25, TotalSugars: 15.29,
                AddedSugars: null, VitaminD: 0, Calcium: 6.25, Iron: 0.325, Potassium: 447.5, Phosphorus: 27.5,
                Magnesium: 33.75, Zinc: 0.1875, Selenium: 1.25)
        });
        diary.Save(banana);
        // Exercise the additive upgrade against a diary saved before transfer identities existed.
        using (var old = Open(source))
            Execute(old, "DROP TRIGGER entries_transfer_identity; DROP INDEX entries_transfer_id; " +
                "ALTER TABLE entries DROP COLUMN transfer_id; ALTER TABLE entries DROP COLUMN windows_origin; PRAGMA user_version = 18;");
        var custom = new CalorieContext.Mobile.CustomFood(Guid.NewGuid().ToString("N"), "Homemade dressing", "2 tbsp",
            new(21.5, null, 0, 1.5));
        diary.SaveCustomFood(custom, editing: false, custom.ForDiary(start, "Lunch", 1.5));
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Berry oat bake", 2, null,
            [new("Oats", 70, null, null, new(300, 10, 52, 5))]);
        diary.SaveRecipe(recipe, editing: false);
        diary.Save(recipe.ForDiary(end, "Dinner", recipe.BatchNutrition, 0.5, RecipePortionUnit.Servings));
        diary.Save(banana with { Day = start.AddDays(-1), Name = "Outside the date range" });
        diary.Save(banana with { Name = "Planned food" }, EntryDestination.Draft);

        using var windows = Open(destination);
        CreateWindowsTables(windows);
        Execute(windows, """
            INSERT INTO entries (id,day,meal,name,serving,quantity,calories,protein,carbs,fat)
            VALUES (19,'2026-12-04','Morning snack','Windows snack','1 bar',2,40,0,3,2);
            INSERT INTO settings VALUES ('calorie_target',1900);
            """);
        AndroidDiaryImport.CreateTable(windows);
        using (var windowsBackup = BackupWindows(windows, directory))
            diary.Import(windowsBackup, useTargets: false);

        var firstExport = diary.ReadDiaryTransfer(start, end);
        using (var output = File.Create(exportPath)) firstExport.Write(output);
        var transfer = AndroidDiaryFile.Read(exportPath);
        Equal(4, transfer.Entries.Length, "The date range includes its endpoints and only logged food entries");
        Check(transfer.Entries.SequenceEqual(firstExport.Entries), "The file preserves all the exported data");
        Equal("g", transfer.Entries[0].Serving, "Gram portions have an editable gram unit");
        Equal(125d, transfer.Entries[0].Quantity, "Gram amount is unchanged");
        var product = transfer.Entries.Single(entry => entry.Name == custom.Name);
        Equal("2 tbsp", product.Serving, "Custom food serving is preserved");
        Equal(1.5d, product.Quantity, "Custom food fraction is preserved");
        Equal<double?>(null, product.Nutrition.Protein, "Unknown protein remains unknown");
        Equal<double?>(0d, product.Nutrition.Carbs, "A reported zero is preserved");
        var batch = transfer.Entries.Single(entry => entry.Name == recipe.Name);
        Equal(0.5d, batch.Quantity, "Recipe fraction is preserved");
        Equal<double?>(75d, batch.Nutrition.Calories, "Recipe is exported as logged, already scaled to its portion");
        Check(!File.ReadAllText(exportPath).Contains("MatchKey", StringComparison.Ordinal), "Only transfer fields are serialized");

        var importer = new AndroidDiaryImport(destination);
        var preview = importer.Preview(transfer);
        Equal(3, preview.Count(row => row.Disposition == AndroidDiaryDisposition.Ready), "Three new foods are ready");
        Equal(AndroidDiaryDisposition.AlreadyInWindows, preview.Single(row => row.Food.WindowsOrigin is not null).Disposition,
            "A Windows entry returned from Android is recognized");
        var selection = transfer.Entries.Select(food => food.Id).ToHashSet();
        var imported = importer.Apply(transfer, selection);
        Equal(new AndroidDiaryImportResult(3, 1, end), imported, "First import appends only new entries");
        Equal(258.5d, (double)Scalar(windows, "SELECT SUM(calories) FROM entries;"), "Both days have the original calorie totals");
        Equal(1900d, (double)Scalar(windows, "SELECT value FROM settings WHERE key='calorie_target';"), "Current target stays intact");
        Equal("1.25", Scalar(windows, "SELECT CAST(sodium AS TEXT) FROM entries WHERE name='Bananas, raw';"), "Sodium is intact");
        Check(((string)Scalar(windows, "SELECT additional_nutrients FROM entries WHERE name='Bananas, raw';")).Contains("33.75"),
            "Additional logged nutrients reach Windows storage");
        Equal(4, importer.Preview(transfer).Count(row => row.Disposition == AndroidDiaryDisposition.AlreadyInWindows), "Reopen preview catches all duplicates");
        Equal(new AndroidDiaryImportResult(0, 4, null), importer.Apply(transfer, selection), "Retry is idempotent");

        Execute(windows, "UPDATE entries SET calories=123 WHERE name='Bananas, raw'; DELETE FROM entries WHERE name='Berry oat bake';");
        Equal(new AndroidDiaryImportResult(0, 4, null), importer.Apply(transfer, selection), "Retry preserves Windows edits and deletions");
        Equal(123d, (double)Scalar(windows, "SELECT calories FROM entries WHERE name='Bananas, raw';"), "A later edit remains applied");
        diary.Save(banana);
        var overlap = diary.ReadDiaryTransfer(start, start);
        Check(overlap.Entries.Any(food => !selection.Contains(food.Id)), "An identical second entry has a distinct identity");
        Equal(1, importer.Apply(overlap, overlap.Entries.Select(food => food.Id).ToHashSet()).Added,
            "An overlapping export skips prior IDs without collapsing independently logged entries");

        using var androidArchive = new MemoryStream();
        diary.ExportBackup(androidArchive, directory, DateTimeOffset.UtcNow);
        androidArchive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(androidArchive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        Check(restored.ReadDiaryTransfer(start, end).Entries.SequenceEqual(diary.ReadDiaryTransfer(start, end).Entries),
            "An Android backup and restore preserve transfer identity and origin");

        CheckPossibleMatchAndRollback(windows, importer, transfer);
        var invalid = JsonNode.Parse(File.ReadAllText(exportPath))!.AsObject();
        invalid["Entries"]!.AsArray().Add(invalid["Entries"]![0]!.DeepClone());
        File.WriteAllText(exportPath, invalid.ToJsonString());
        Throws<InvalidDataException>(() => AndroidDiaryFile.Read(exportPath), "A file with a repeated ID is rejected");
    }

    private static void CheckPossibleMatchAndRollback(SqliteConnection windows, AndroidDiaryImport importer, AndroidDiaryFile transfer)
    {
        var origin = transfer.Entries.Single(entry => entry.WindowsOrigin is not null);
        var ambiguous = origin with { Id = Guid.NewGuid(), WindowsOrigin = null };
        var newBatch = transfer with { Entries = [ambiguous] };
        Equal(AndroidDiaryDisposition.PossibleMatch, importer.Preview(newBatch).Single().Disposition,
            "An exact-looking copy without identity is offered for review");
        Equal(0, importer.Apply(newBatch, new HashSet<Guid>()).Added, "A deselected possible match is left out");

        newBatch = transfer with { Entries = transfer.Entries.Take(2).Select(food => food with { Id = Guid.NewGuid() }).ToArray() };
        Execute(windows, """
            CREATE TRIGGER fail_test_import BEFORE INSERT ON entries WHEN NEW.name='Homemade dressing'
            BEGIN SELECT RAISE(ABORT, 'Test import failure'); END;
            """);
        var selection = newBatch.Entries.Select(food => food.Id).ToHashSet();
        var before = Scalar(windows, "SELECT COUNT(*) FROM entries;");
        Throws<SqliteException>(() => importer.Apply(newBatch, selection), "Write failure causes a rollback");
        Equal(before, Scalar(windows, "SELECT COUNT(*) FROM entries;"), "No part of the failed import survives");
        Execute(windows, "DROP TRIGGER fail_test_import;");
        Equal(2, importer.Apply(newBatch, selection).Added, "All entries can be imported after retry");
    }

    private static void CheckReturn(string directory)
    {
        var day = new DateOnly(2026, 12, 10);
        string path = Path.Combine(directory, "windows-return.sqlite");
        var android = new DiaryStore(Path.Combine(directory, "android-return.sqlite"));
        android.Save(new MobileEntry(0, day, "Breakfast", "Oats", 40, 123, new(150, 5, 27, 3)
        {
            Details = new(1, 0, 0, 4, 4, 1, null, 0, 20, 1, 100, 80, 40, 1, 5) { CatalogCategory = "Cereal" }
        }));
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Berry bake", 4, null,
            [new("Oats", 125, null, null, new(400, 12, 60, 10))]);
        android.SaveRecipe(recipe, editing: false);
        android.Save(recipe.ForDiary(day, "Lunch", recipe.BatchNutrition, 1, RecipePortionUnit.Servings));
        var original = android.ReadDiaryTransfer(day, day);
        using var windows = Open(path);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(path);
        Equal(2, importer.Apply(original, original.Entries.Select(food => food.Id).ToHashSet()).Added, "Windows imports both Android entries");

        using (var unedited = BackupWindows(windows, directory))
        {
            var preview = android.PreviewImport(unedited);
            Equal(2, preview.AlreadyImported, "Both unedited linked entries are already on Android");
            Equal(0, preview.NewEntries + preview.DiaryChanges.Count, "Untouched linked entries need no decisions");
        }

        Execute(windows, """
            UPDATE entries SET meal='Dinner', quantity=80, calories=300, protein=10, carbs=54, fat=6,
                satfat=2, sodium=8, fiber=8, sugar=2, calcium=40 WHERE name='Oats';
            """);
        using (var command = windows.CreateCommand())
        {
            command.CommandText = "UPDATE entries SET potassium=200, phosphorus=160, additional_nutrients=$extra WHERE name='Oats';";
            command.Parameters.AddWithValue("$extra", System.Text.Json.JsonSerializer.Serialize(new AdditionalDiaryNutrients(0, 0, 2, 80, 2, 10)));
            command.ExecuteNonQuery();
        }
        Execute(windows, "UPDATE entries SET quantity=.5, calories=50, protein=1.5, carbs=7.5, fat=1.25 WHERE name='Berry bake';");
        using var edited = BackupWindows(windows, directory);
        var previewWithEdits = android.PreviewImport(edited);
        Equal(2, previewWithEdits.DiaryChanges.Count, "Changed portions and meals require review");
        Equal(0, previewWithEdits.NewEntries, "The edits refer to existing rows");
        Throws<DiaryReviewRequiredException>(() => android.Import(edited, useTargets: false), "Import requires reviewed choices");

        var oats = android.ReadDay(day).Single(food => food.Name == "Oats");
        android.Save(oats with { Meal = "Afternoon snack" });
        Throws<DiaryReviewRequiredException>(() => android.Import(edited, false, choices: Decide(previewWithEdits)),
            "A change after preview requires a refreshed review");
        Equal(2, android.ReadDay(day).Count, "Stale choices leave the diary intact");

        var choices = Decide(android.PreviewImport(edited));
        var applied = android.Import(edited, false, choices: choices);
        Equal(1, applied.UpdatedEntries, "The chosen Windows version is applied once");
        Equal(1, applied.KeptAndroid, "The other chosen Android version is kept");
        Equal(0, applied.AddedEntries, "No duplicate copies are added");
        Equal(day, applied.LatestDiaryDay, "The updated day is available to open");
        var final = android.ReadDay(day);
        var updated = final.Single(food => food.Name == "Oats");
        Equal(oats.Id, updated.Id, "The existing diary row is edited in place");
        Equal(oats.FoodId, updated.FoodId, "The Android catalog link is preserved");
        Equal("Cereal", updated.Nutrition.Details.CatalogCategory, "Android food metadata is preserved");
        Equal("Dinner", updated.Meal, "Windows meal wins when selected");
        Equal(80d, updated.Grams, "Windows gram portion wins when selected");
        Equal(80d, updated.Nutrition.Details.Magnesium, "The chosen nutrition remains complete");
        Equal(1d, final.Single(food => food.Name == recipe.Name).Quantity, "The kept Android recipe portion is unchanged");
        Equal(2, android.PreviewImport(edited).AlreadyImported, "The same Windows snapshot does not reopen an applied choice");
        Equal(0, android.Import(edited, useTargets: false).AddedEntries, "Reimport remains idempotent");

        var freshPhone = new DiaryStore(Path.Combine(directory, "android-fresh.sqlite"));
        Equal(2, freshPhone.Import(edited, useTargets: false).AddedEntries, "An empty phone can import both linked rows");
        Check(original.Entries.Select(food => food.Id).ToHashSet().SetEquals(freshPhone.ReadDiaryTransfer(day, day).Entries.Select(food => food.Id)),
            "A Windows backup seeds the same transfer identities on a new phone");

        Execute(windows, "UPDATE entries SET meal='Snacks' WHERE name='Berry bake';");
        using var newer = BackupWindows(windows, directory);
        Equal(1, android.PreviewImport(newer).DiaryChanges.Count, "A newer Windows edit can be reviewed again");

        using var archive = new MemoryStream();
        android.ExportBackup(archive, directory, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var recovery = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "android-return-restored.sqlite"));
        restored.RestoreAndroidBackup(recovery, directory, null);
        Equal(2, restored.PreviewImport(edited).AlreadyImported, "Android recovery preserves the links and the review decisions");

        static Dictionary<Guid, WindowsDiaryChoice> Decide(ImportPreview preview) =>
            preview.DiaryChanges.ToDictionary(change => change.TransferId, change => new WindowsDiaryChoice(change, change.Android.Name == "Oats"));
    }

    private static void CheckLegacyLink(string directory)
    {
        var day = new DateOnly(2026, 12, 11);
        string path = Path.Combine(directory, "windows-legacy-link.sqlite");
        var phone = new DiaryStore(Path.Combine(directory, "android-legacy-link.sqlite"));
        phone.Save(new MobileEntry(0, day, "Lunch", "Older log", 40, null, new(50, 3, 4, 2)));
        var original = phone.ReadDiaryTransfer(day, day);
        using var windows = Open(path);
        CreateWindowsTables(windows);
        Execute(windows, "CREATE TABLE android_diary_imports(transfer_id TEXT NOT NULL PRIMARY KEY);");
        using (var command = windows.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO entries(id,day,meal,name,serving,quantity,calories,protein,carbs,fat)
                VALUES(1,'2026-12-11','Lunch','Older log','g',40,50,3,4,2);
                INSERT INTO android_diary_imports(transfer_id) VALUES ($id);
                """;
            command.Parameters.AddWithValue("$id", original.Entries.Single().Id.ToString("N"));
            command.ExecuteNonQuery();
        }
        using (var old = BackupWindows(windows, directory))
            Equal<Guid?>(null, old.Entries.Single().TransferId, "The v0.6.31 backup can still be read");
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(path);
        Equal(AndroidDiaryDisposition.LinkExisting, importer.Preview(original).Single().Disposition, "A uniquely matching earlier import can be linked");
        Equal(0, importer.Apply(original, new HashSet<Guid>()).Linked, "Repair needs an explicit selection");
        Execute(windows, "INSERT INTO entries(day,meal,name,serving,quantity,calories,protein,carbs,fat) " +
            "SELECT day,meal,name,serving,quantity,calories,protein,carbs,fat FROM entries WHERE id=1;");
        Equal(AndroidDiaryDisposition.AlreadyInWindows, importer.Preview(original).Single().Disposition, "An ambiguous old import cannot be linked");
        Execute(windows, "DELETE FROM entries WHERE id=2;");

        var selected = original.Entries.Select(entry => entry.Id).ToHashSet();
        var linked = importer.Apply(original, selected);
        Equal(1, linked.Linked, "The existing row is linked to its original Android ID");
        Equal(0, linked.Added, "Linking does not write a second Windows row");
        using (var revised = BackupWindows(windows, directory))
        {
            Equal(original.Entries.Single().Id, revised.Entries.Single().TransferId, "The Windows backup carries the identity");
            Equal(1, phone.PreviewImport(revised).AlreadyImported, "The linked older entry is recognized on Android");
        }
        Execute(windows, "DELETE FROM entries WHERE id=1; INSERT INTO entries(id,day,meal,name,serving,quantity,calories,protein,carbs,fat) " +
            "VALUES(1,'2026-12-11','Lunch','Older log','g',40,50,3,4,2);");
        Equal(AndroidDiaryDisposition.AlreadyInWindows, importer.Preview(original).Single().Disposition, "Reused Windows row IDs do not inherit a deleted entry's link");
        using var reused = BackupWindows(windows, directory);
        Equal<Guid?>(null, reused.Entries.Single().TransferId, "The replacement Windows row is unlinked");
    }

    private static void CheckWindowsReview(string directory)
    {
        var day = new DateOnly(2026, 12, 11);
        var phone = new DiaryStore(Path.Combine(directory, "android-edit.sqlite"));
        phone.Save(new MobileEntry(0, day, "Breakfast", "Oats", 50, 123, new(150, 5, 27, 3)
        {
            Details = new(1, 0, 0, 4, 4, 1, null, 0, 20, 1, 100, 80, 40, 1, 5)
        }));
        phone.Save(new MobileEntry(0, day, "Lunch", "Dressing", null, null, new(100, null, 0, 10))
            { Serving = "1 tbsp", Quantity = 1 });
        phone.Save(new MobileEntry(0, day, "Snacks", "Apple", 120, 127, new(63, 0.3, 17, 0.2)));

        var initial = phone.ReadDiaryTransfer(day, day);
        string path = Path.Combine(directory, "windows-edit.sqlite");
        using var windows = Open(path);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(path);
        Equal(3, importer.Apply(initial, Ids(initial)).Added, "The first export records all three Windows links");
        long oatsId = (long)Scalar(windows, "SELECT id FROM entries WHERE name='Oats';");
        Execute(windows, "UPDATE entries SET food_id=21,food_kind='Generic',oxalate=5 WHERE name='Oats'; " +
            "UPDATE entries SET quantity=3,calories=300 WHERE name='Dressing';");

        var previous = phone.ReadDay(day);
        var oats = previous.Single(entry => entry.Name == "Oats");
        var dressing = previous.Single(entry => entry.Name == "Dressing");
        phone.Save(oats with { Meal = "Dinner", Grams = 75, Nutrition = oats.Nutrition.Scale(1.5) });
        phone.Save(dressing with { Quantity = 2, Nutrition = dressing.Nutrition.Scale(2) });
        phone.Save(new MobileEntry(0, day, "Dinner", "Toast", 33, 129, new(80, 2, 16, 1)));

        var edited = phone.ReadDiaryTransfer(day, day);
        var preview = importer.Preview(edited);
        Equal(2, preview.Count(row => row.Disposition == AndroidDiaryDisposition.NeedsReview), "Both edited entries need a Windows decision");
        Equal(1, preview.Count(row => row.Disposition == AndroidDiaryDisposition.AlreadyInWindows), "The unchanged entry is already present");
        Equal(1, preview.Count(row => row.Disposition == AndroidDiaryDisposition.Ready), "The new food is ready to add");
        var oatsChange = preview.Single(row => row.Food.Name == "Oats").Change!;
        Equal(50d, oatsChange.Windows.Quantity, "The comparison includes the stored Windows portion");
        Equal(75d, oatsChange.Android.Quantity, "The comparison includes the Android edit");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(edited, Ids(edited)), "The changed entries must be reviewed");
        var stale = SelectBoth(preview);
        Execute(windows, "UPDATE entries SET meal='Morning snack' WHERE name='Dressing';");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(edited, Ids(edited), stale), "A later Windows edit requires a refreshed review");
        Equal(3L, (long)Scalar(windows, "SELECT count(*) FROM entries;"), "Stale choices do not partially add the new food");

        var result = importer.Apply(edited, Ids(edited), SelectBoth(importer.Preview(edited)));
        Equal(1, result.Updated, "One Windows row takes the Android edit");
        Equal(1, result.KeptWindows, "One Windows row keeps the local edit");
        Equal(1, result.Added, "The new food is added alongside the reviewed entries");
        Equal(day, result.LatestDiaryDay, "The affected diary day can be opened");
        using (var command = windows.CreateCommand())
        {
            command.CommandText = $"SELECT {DiaryEntryStorage.EntryFields} FROM entries WHERE name='Oats';";
            using var rows = command.ExecuteReader();
            Check(rows.Read(), "The updated food is present");
            var applied = DiaryEntryStorage.ReadEntry(rows);
            Equal(oatsId, applied.Id, "Applying Android edits preserves the Windows row ID");
            Equal("Dinner", applied.Meal, "The Android meal is applied");
            Equal(75d, applied.Quantity, "The Android quantity is applied");
            Equal<double?>(225d, applied.Calories, "The Android calorie amount is preserved");
            Equal<double?>(60d, applied.Nutrition.Additional.Magnesium, "The Android mineral amount is preserved");
            Equal<long?>(21L, applied.FoodId, "The existing Windows food association is retained");
            Equal<double?>(7.5d, applied.Nutrition.Oxalate, "Known Windows oxalate scales for the same serving basis");
        }
        Equal(3d, (double)Scalar(windows, "SELECT quantity FROM entries WHERE name='Dressing';"), "Keeping Windows preserves its portion");
        Equal("Morning snack", Scalar(windows, "SELECT meal FROM entries WHERE name='Dressing';"), "Keeping Windows preserves its meal");

        Equal(AndroidDiaryDisposition.Reviewed, importer.Preview(edited).Single(row => row.Food.Name == "Dressing").Disposition,
            "The same Android revision remembers the Keep Windows choice");
        Equal(new AndroidDiaryImportResult(0, 4, null), importer.Apply(edited, Ids(edited)), "Repeating the file creates no copies or reviews");
        Execute(windows, "UPDATE entries SET meal='Lunch' WHERE name='Oats';");
        Equal(AndroidDiaryDisposition.Reviewed, importer.Preview(edited).Single(row => row.Food.Name == "Oats").Disposition,
            "Replaying a used Android revision does not overwrite a later Windows edit");
        Equal(AndroidDiaryDisposition.Reviewed, importer.Preview(initial).Single(row => row.Food.Name == "Oats").Disposition,
            "A past applied Android snapshot is recognized after later edits");

        phone.Save(dressing with { Meal = "Evening snack", Quantity = 2, Nutrition = dressing.Nutrition.Scale(2) });
        Equal(AndroidDiaryDisposition.NeedsReview, importer.Preview(phone.ReadDiaryTransfer(day, day)).Single(row => row.Food.Name == "Dressing").Disposition,
            "A newer Android edit is available to review even after keeping Windows on the prior edit");

        var shifted = edited.Entries.Single(food => food.Name == "Oats") with { Day = day.AddDays(-4) };
        var outside = new AndroidDiaryFile(shifted.Day, shifted.Day, [shifted]);
        var shiftedPreview = importer.Preview(outside);
        Equal(AndroidDiaryDisposition.NeedsReview, shiftedPreview.Single().Disposition, "The link finds a Windows entry outside the selected Android date range");
        Equal(1, importer.Apply(outside, Ids(outside), SelectBoth(shiftedPreview)).Updated, "A reviewed date change updates the existing row");
        Equal(4L, (long)Scalar(windows, "SELECT count(*) FROM entries;"), "The date change creates no duplicate entries");

        string copyPath = Path.Combine(directory, "windows-edit-copy.sqlite");
        using (var restored = Open(copyPath)) windows.BackupDatabase(restored);
        var copiedImporter = new AndroidDiaryImport(copyPath);
        Equal(2, copiedImporter.Preview(edited).Count(row => row.Disposition == AndroidDiaryDisposition.Reviewed),
            "A Windows snapshot preserves decisions from both choices");

        static HashSet<Guid> Ids(AndroidDiaryFile transfer) => transfer.Entries.Select(food => food.Id).ToHashSet();
        static Dictionary<Guid, AndroidDiaryChoice> SelectBoth(IEnumerable<AndroidDiaryPreviewRow> rows) =>
            rows.Select(row => row.Change).OfType<AndroidDiaryChange>()
                .ToDictionary(change => change.Android.Id, change => new AndroidDiaryChoice(change, change.Android.Name == "Oats"));
    }

    private static void CreateWindowsTables(SqliteConnection windows) => Execute(windows, """
        CREATE TABLE settings (key TEXT PRIMARY KEY, value REAL);
        CREATE TABLE entries (id INTEGER PRIMARY KEY, day TEXT, meal TEXT, name TEXT, serving TEXT, quantity REAL,
            calories REAL, carbs REAL, fat REAL, protein REAL, fiber REAL, satfat REAL, cholesterol REAL, sodium REAL,
            sugar REAL, calcium REAL, food_id INTEGER, food_kind TEXT, added_sugars REAL, oxalate REAL, potassium REAL,
            phosphorus REAL, nutrient_sources TEXT, additional_nutrients TEXT);
        """);

    private static WindowsBackup BackupWindows(SqliteConnection windows, string directory)
    {
        string path = Path.Combine(directory, $"windows-snapshot-{Guid.NewGuid():N}.sqlite");
        try
        {
            using (var copy = Open(path)) windows.BackupDatabase(copy);
            using var snapshot = File.OpenRead(path);
            using var archive = new MemoryStream();
            DiaryBackupArchive.Write(snapshot, archive, DateTimeOffset.UtcNow);
            archive.Position = 0;
            return WindowsBackupReader.Read(archive, directory);
        }
        finally { File.Delete(path); }
    }

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, ForeignKeys = true }.ToString());
        connection.Open();
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql) => Scalar(connection, sql);

    private static object Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()!;
    }

    private static void Throws<T>(Action action, string context) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(context);
    }

    private static void Equal<T>(T expected, T actual, string context) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{context}. Expected {expected}, got {actual}.");

    private static void Check(bool success, string context)
    {
        if (!success) throw new InvalidOperationException(context);
    }
}
