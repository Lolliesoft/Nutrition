using System.Text.Json.Nodes;
using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;
using MobileEntry = CalorieContext.Mobile.DiaryEntry;

internal static partial class AndroidDiaryTransferChecks
{
    internal static void Run()
    {
        var workspace = Directory.CreateTempSubdirectory("cc-diary-transfer-");
        try
        {
            CheckCalendarExchange(workspace.FullName);
            CheckTransfer(workspace.FullName);
            CheckReturn(workspace.FullName);
            CheckLongHistoryRoundTrip(workspace.FullName);
            CheckBrokenWindowsLinks(workspace.FullName);
            CheckLegacyLink(workspace.FullName);
            CheckWindowsReview(workspace.FullName);
            CheckEncryptedExchange(workspace.FullName);
            CheckEncryptedLegacyLink(workspace.FullName);
            CheckSharedFolderExchange(workspace.FullName);
            CheckSharedDiaryInbox(workspace.FullName);
            CheckSharedFileReviews(workspace.FullName);
            CheckWaterExchange(workspace.FullName);
            CheckNoteExchange(workspace.FullName);
            CheckWeightExchange(workspace.FullName);
            CheckActivityExchange(workspace.FullName);
            CheckWorkoutRoundTrip(workspace.FullName);
            CheckDailyTargetExchange(workspace.FullName);
            CheckCustomFoodExchange(workspace.FullName);
            CheckSavedMealExchange(workspace.FullName);
            CheckMealDraftExchange(workspace.FullName);
        }
        finally { SqliteConnection.ClearAllPools(); workspace.Delete(recursive: true); }
        Console.WriteLine("Android and Windows diary transfer checks passed for edits, duplicate tracking, older links, and backup restoration.");
        Console.WriteLine("Three-year diary upgrade and restore passed with 4,384 foods, a Windows correction, replay, and damaged-link checks.");
        Console.WriteLine("Encrypted diary transfer passed for both directions, passphrases, file authentication, legacy links, and replays.");
        Console.WriteLine("Shared diary exchange passed for file selection, conflicting edits, and repeat checks.");
        Console.WriteLine("Shared diary inbox passed for pending counts, out-of-order files, independent reviews, and file replacement on both platforms.");
        Console.WriteLine("Shared file reviews passed for exact bytes, partial imports, replays, and backup restore.");
        Console.WriteLine("Water diary exchange passed for exact amounts, review choices, corrections to zero, older files, and backup restore.");
        Console.WriteLine("Diary note exchange passed for multiline text, edits, cleared notes, repeat reviews, older files, and backup restore.");
        Console.WriteLine("Weight check-in exchange passed for original units, corrected and cleared values, repeat reviews, and backup restore.");
        Console.WriteLine("Activity exchange passed for stable session IDs, optional energy, edits and removals, migration, reports, and backup restore.");
        Console.WriteLine("Daily target exchange passed for per-goal choices, explicit clears, stale reviews, replays, diary progress, and backup restore.");
        Console.WriteLine("Custom food exchange passed for stable identities, serving and nutrient edits, old versions, and backup restore.");
        Console.WriteLine("Saved meal exchange passed for ordered portions, stable identities, rename conflicts, replays, and backup restore.");
        Console.WriteLine("Meal Planner exchange passed for dated drafts, exact portions, changing and clearing drafts, replays, and backup restore.");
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
        diary.Save(recipe.ForDiary(end, "Dinner", recipe.BatchNutrition, 0.5, PortionUnit.Servings));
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

    private static void CheckLongHistoryRoundTrip(string directory)
    {
        var first = new DateOnly(2024, 1, 1);
        var last = new DateOnly(2026, 12, 31);
        const int count = 1096 * 4;
        string path = Path.Combine(directory, "long-history.sqlite");
        // Start before transfer IDs existed. Daily meals repeat, so matching by name or portion would lose data.
        using (var db = Open(path))
            Execute(db, """
                CREATE TABLE entries (id INTEGER PRIMARY KEY AUTOINCREMENT, day TEXT, meal TEXT, name TEXT,
                    grams REAL, food_id INTEGER, calories REAL, protein REAL, carbs REAL, fat REAL);
                WITH RECURSIVE days(n) AS (VALUES (0) UNION ALL SELECT n+1 FROM days WHERE n < 1095),
                    foods(meal, name, grams, calories, protein) AS (
                        VALUES ('Breakfast','Oats',40,152,5), ('Lunch','Rice',120,160,3),
                               ('Dinner','Beans',180,240,14), ('Snacks','Apple',100,52,NULL))
                INSERT INTO entries(day, meal, name, grams, calories, protein, carbs, fat)
                SELECT date('2024-01-01','+' || n || ' days'), meal, name, grams, calories, protein, 20, 0
                FROM days CROSS JOIN foods;
                """);
        var upgraded = new DiaryStore(path);
        var original = upgraded.ReadDiaryTransfer(first, last);
        Equal(count, Ids(original).Count, "Upgrade assigns distinct IDs even to repeated meals");
        using var archive = new MemoryStream();
        upgraded.StageVerifiedBackup(archive, directory, DateTimeOffset.UtcNow);
        using var prepared = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "long-history-restored.sqlite"));
        restored.RestoreAndroidBackup(prepared, directory, null);
        var transfer = restored.ReadDiaryTransfer(first, last);
        Check(original.Entries.SequenceEqual(transfer.Entries), "Every portion and transfer ID survives the restore");

        string windowsPath = Path.Combine(directory, "long-history-windows.sqlite");
        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(windowsPath);
        Equal(count, importer.Apply(transfer, Ids(transfer)).Added, "All three years reach Windows");
        Execute(windows, "UPDATE entries SET calories=180 WHERE day='2024-02-29' AND name='Rice';");
        using var edited = BackupWindows(windows, directory);
        var preview = restored.PreviewImport(edited);
        Equal(count - 1, preview.AlreadyImported, "All unchanged portions still match after the Windows round trip");
        Equal(0, preview.NewEntries, "The corrected meal is not a new entry");
        var correction = preview.DiaryChanges.Single();
        var choices = new Dictionary<Guid, WindowsDiaryChoice> { [correction.TransferId] = new(correction, true) };
        Equal(1, restored.Import(edited, false, choices: choices).UpdatedEntries, "Only leap day's lunch is corrected");
        Equal(count, restored.PreviewImport(edited).AlreadyImported, "Replaying the Windows backup needs no further decisions");
        var after = restored.ReadDiaryTransfer(first, last);
        Equal(count, after.Entries.Length, "No entries are added or dropped by the correction");
        var corrected = after.Entries.Single(food => food.Id == correction.TransferId);
        Check(corrected.Day == new DateOnly(2024, 2, 29) && corrected.Name == "Rice" && corrected.Nutrition.Calories == 180,
            "The correction keeps the original date, meal identity, and updated calories");
        Check(original.Entries.Where(food => food.Id != correction.TransferId).SequenceEqual(
            after.Entries.Where(food => food.Id != correction.TransferId)), "Untouched days and missing values stay intact");
    }

    private static void CheckBrokenWindowsLinks(string directory)
    {
        using var windows = Open(Path.Combine(directory, "damaged-windows-links.sqlite"));
        CreateWindowsTables(windows);
        Execute(windows, """
            INSERT INTO entries (id, day, meal, name, serving, quantity, calories)
            VALUES (1, '2026-12-10', 'Breakfast', 'Oats', 'g', 40, 150);
            CREATE TABLE android_diary_imports(transfer_id TEXT, entry_id INTEGER);
            INSERT INTO android_diary_imports VALUES (lower(hex(randomblob(16))), 1), (lower(hex(randomblob(16))), 1);
            """);
        Throws<InvalidDataException>(() => BackupWindows(windows, directory),
            "Two links on one Windows meal cannot duplicate a portion in the Android diary");
        Execute(windows, "DELETE FROM android_diary_imports; INSERT INTO android_diary_imports VALUES (NULL, 1);");
        Throws<InvalidDataException>(() => BackupWindows(windows, directory),
            "A linked Windows meal without an ID cannot be mistaken for a new entry");
        Execute(windows, "ALTER TABLE android_diary_imports DROP COLUMN transfer_id;");
        Throws<InvalidDataException>(() => BackupWindows(windows, directory),
            "A broken transfer table must not silently fall back to unlinked import");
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
        android.Save(recipe.ForDiary(day, "Lunch", recipe.BatchNutrition, 1, PortionUnit.Servings));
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

    private static void CheckEncryptedExchange(string directory)
    {
        const string passphrase = "Café on the balcony ";
        var day = new DateOnly(2026, 12, 11);
        string windowsPath = Path.Combine(directory, "encrypted-windows.sqlite");
        var phone = new DiaryStore(Path.Combine(directory, "encrypted-android.sqlite"));
        var oats = new MobileEntry(0, day, "Breakfast", "Oats from Android", 40, 123, new(150, 5, 27, 3)
        {
            Details = default(NutritionDetails) with { Magnesium = 10 }
        });
        phone.Save(oats);
        phone.Save(oats with { Name = "Out of range", Day = day.AddDays(1) });
        phone.Save(oats with { Name = "Only a draft" }, EntryDestination.Draft);
        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        Execute(windows, """
            INSERT INTO entries (id,day,meal,name,serving,quantity,calories,protein,carbs,fat)
            VALUES (19,'2026-12-11','Lunch','Snack from Windows','1 bar',1,70,NULL,0,2),
                   (20,'2026-12-12','Lunch','Outside Windows range','1 serving',1,120,10,4,2);
            INSERT INTO settings VALUES ('calorie_target',1900);
            """);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(windowsPath);
        var initial = phone.ReadDiaryTransfer(day, day);
        var encrypted = Protect(initial, DiaryTransferSource.Android, passphrase);
        Check(!encrypted.AsSpan().SequenceEqual(Protect(initial, DiaryTransferSource.Android, passphrase)),
            "Exports use a new salt and nonce even with the same diary and passphrase");
        Check(!System.Text.Encoding.UTF8.GetString(encrypted).Contains("Oats from Android", StringComparison.Ordinal),
            "Food names are inside the encrypted payload");
        Throws<InvalidDataException>(() => Unlock(encrypted, DiaryTransferSource.Android, passphrase.TrimEnd()),
            "A different passphrase cannot unlock the diary");
        Throws<InvalidDataException>(() => Unlock(encrypted, DiaryTransferSource.Windows, passphrase),
            "The authenticated source is checked");
        var tampered = (byte[])encrypted.Clone();
        tampered[^17] ^= 0x01;
        Throws<InvalidDataException>(() => Unlock(tampered, DiaryTransferSource.Android, passphrase), "Ciphertext changes are rejected");
        tampered = (byte[])encrypted.Clone();
        tampered[9] = (byte)DiaryTransferSource.Windows;
        Throws<InvalidDataException>(() => Unlock(tampered, DiaryTransferSource.Windows, passphrase), "Header changes are rejected");
        Throws<InvalidDataException>(() => Unlock(encrypted[..^1], DiaryTransferSource.Android, passphrase), "Truncation is rejected");
        Throws<InvalidDataException>(() => Unlock([.. encrypted, 42], DiaryTransferSource.Android, passphrase), "Trailing data is rejected");
        Equal(2L, (long)Scalar(windows, "SELECT count(*) FROM entries;"), "Failed unlocks leave the Windows diary untouched");

        var androidFile = Unlock(encrypted, DiaryTransferSource.Android, passphrase);
        Check(initial.Entries.SequenceEqual(androidFile.Entries), "Encryption preserves the dated Android food snapshots");
        Equal(1, importer.Apply(androidFile, Ids(androidFile)).Added, "Windows adds the Android food once");
        Execute(windows, "UPDATE entries SET meal='Dinner',quantity=80,calories=300,protein=10,carbs=54,fat=6,additional_nutrients='{\"Magnesium\":20}' WHERE name='Oats from Android';");
        var windowsFile = importer.ReadForExport(day, day);
        Check(windowsFile.Entries.SequenceEqual(importer.ReadForExport(day, day).Entries), "New Windows foods have a stable transfer ID");
        Equal(2, windowsFile.Entries.Length, "Windows exports only the selected dates");
        Equal(1900d, (double)Scalar(windows, "SELECT value FROM settings WHERE key='calorie_target';"), "Diary exchange leaves the Windows target intact");

        var returnBytes = Protect(windowsFile, DiaryTransferSource.Windows, passphrase);
        Throws<InvalidDataException>(() => Unlock(returnBytes, DiaryTransferSource.Windows, "wrong passphrase"),
            "Android cannot preview a file with the wrong passphrase");
        Check(initial.Entries.SequenceEqual(phone.ReadDiaryTransfer(day, day).Entries), "The Android diary is untouched by a failed unlock");
        using var returned = WindowsBackup.FromDiaryTransfer(Unlock(returnBytes, DiaryTransferSource.Windows, passphrase));
        var preview = phone.PreviewImport(returned);
        Equal(1, preview.NewEntries, "A new Windows food is ready to import");
        var change = preview.DiaryChanges.Single();
        Equal(initial.Entries.Single().Id, change.TransferId, "Android compares its original row to the edited Windows row");
        Throws<DiaryReviewRequiredException>(() => phone.Import(returned, useTargets: false), "Differences require a choice before import");
        var result = phone.Import(returned, useTargets: false, choices: new Dictionary<Guid, WindowsDiaryChoice>
        {
            [change.TransferId] = new(change, UseWindows: true)
        });
        Equal(1, result.UpdatedEntries, "The Windows portion is applied to the original Android food");
        Equal(1, result.AddedEntries, "The Windows-only entry is added");
        var importedOats = phone.ReadDay(day).Single(entry => entry.Name == oats.Name);
        Equal<double?>(80d, importedOats.Grams, "The new portion is logged in grams");
        Equal<double?>(20d, importedOats.Nutrition.Details.Magnesium, "Logged micronutrients cross in both directions");
        Equal("Dinner", importedOats.Meal, "The Windows meal is applied");
        Equal(2, phone.Import(returned, useTargets: false).AlreadyImported, "Opening the same file recognizes both foods");

        phone.Save(importedOats with { Meal = "Breakfast" });
        Equal(2, phone.Import(returned, useTargets: false).AlreadyImported, "Replaying a previously used revision preserves a later local edit");
        Equal("Breakfast", phone.ReadDay(day).Single(entry => entry.Name == oats.Name).Meal, "Android keeps its later change");
        var snack = phone.ReadDay(day).Single(entry => entry.Name == "Snack from Windows");
        phone.Save(snack with { Meal = "Snacks" });
        var androidEdits = Unlock(Protect(phone.ReadDiaryTransfer(day, day), DiaryTransferSource.Android, passphrase),
            DiaryTransferSource.Android, passphrase);
        var choices = importer.Preview(androidEdits).Select(row => row.Change).OfType<AndroidDiaryChange>()
            .ToDictionary(edit => edit.Android.Id, edit => new AndroidDiaryChoice(edit, UseAndroid: true));
        Equal(2, importer.Apply(androidEdits, Ids(androidEdits), choices).Updated, "Windows can review later edits from Android");
        Equal("Snacks", Scalar(windows, "SELECT meal FROM entries WHERE id=19;"), "The Windows-origin food retains its original Windows row");
        Equal(3L, (long)Scalar(windows, "SELECT count(*) FROM entries;"), "Neither direction creates a duplicate");
    }

    private static void CheckEncryptedLegacyLink(string directory)
    {
        var day = new DateOnly(2026, 12, 11);
        string path = Path.Combine(directory, "encrypted-legacy-windows.sqlite");
        var phone = new DiaryStore(Path.Combine(directory, "encrypted-legacy-android.sqlite"));
        using var windows = Open(path);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        Execute(windows, """
            INSERT INTO entries (id,day,meal,name,serving,quantity,calories,protein,carbs,fat)
            VALUES (20,'2026-12-11','Lunch','Legacy snack','1 bar',1,70,NULL,0,2);
            """);
        using (var backup = BackupWindows(windows, directory))
            Equal(1, phone.Import(backup, useTargets: false).AddedEntries, "An older Windows ZIP imported the food without a shared ID");
        var importer = new AndroidDiaryImport(path);
        var snapshot = importer.ReadForExport(day, day).Entries.Single();
        using var transfer = WindowsBackup.FromDiaryTransfer(importer.ReadForExport(day, day));
        Equal(1, phone.PreviewImport(transfer).EntriesToLink, "The original Windows fingerprint finds the legacy food");
        Equal(1, phone.Import(transfer, useTargets: false).LinkedEntries, "The legacy diary food adopts the new shared ID");
        Equal(snapshot.Id, phone.ReadDiaryTransfer(day, day).Entries.Single().Id, "The existing food is linked in place");
        Execute(windows, "UPDATE entries SET quantity=2,calories=140 WHERE id=20;");
        var revised = importer.ReadForExport(day, day);
        Equal(snapshot.WindowsOrigin, revised.Entries.Single().WindowsOrigin, "The Windows origin remains stable after editing");
        using var returned = WindowsBackup.FromDiaryTransfer(revised);
        Equal(1, phone.PreviewImport(returned).DiaryChanges.Count, "Later Windows edits are reviewable after a legacy link");
    }

    private static void CheckSharedFolderExchange(string directory)
    {
        const string passphrase = "Shared folder test phrase";
        var time = new DateTimeOffset(2026, 12, 11, 18, 30, 0, TimeSpan.FromHours(-5));
        var day = new DateOnly(2026, 12, 11);
        string folder = Directory.CreateDirectory(Path.Combine(directory, "shared")).FullName;
        string windowsPath = Path.Combine(directory, "shared-windows.sqlite");
        var phone = new DiaryStore(Path.Combine(directory, "shared-android.sqlite"));
        phone.Save(new MobileEntry(0, day, "Breakfast", "Shared oatmeal", 100, 123, new(100, 3, 19, 2)));
        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(windowsPath);

        Equal<string?>(null, Latest(DiaryTransferSource.Windows), "An empty folder has no Windows updates");
        var original = phone.ReadDiaryTransfer(day, day);
        var androidFile = Send(original, DiaryTransferSource.Android, time);
        Equal(androidFile, Latest(DiaryTransferSource.Android), "Windows finds Android's outgoing file");
        var received = ReadLatest(DiaryTransferSource.Android);
        Equal(1, importer.Apply(received, Ids(received)).Added, "Windows applies the first exchange");

        Send(importer.ReadForExport(day, day), DiaryTransferSource.Windows, time);
        var mobileEntry = phone.ReadDay(day).Single();
        phone.Save(mobileEntry with { Meal = "Lunch", Grams = 125, Nutrition = mobileEntry.Nutrition.Scale(1.25) });
        Execute(windows, "UPDATE entries SET meal='Dinner',quantity=150,calories=150,protein=4.5,carbs=28.5,fat=3;");
        var edited = importer.ReadForExport(day, day);
        var windowsFile = Send(edited, DiaryTransferSource.Windows, time.AddMinutes(1));

        // A provider may expose a staging file before publishing the final name.
        string pending = SharedDiaryExchange.CreateFileName(DiaryTransferSource.Windows, time.AddMinutes(4)) + ".partial";
        File.WriteAllText(Path.Combine(folder, pending), "incomplete");
        File.WriteAllText(Path.Combine(folder, "CalorieContext-Windows.ccdiary"), "manual export");
        File.WriteAllText(Path.Combine(folder, Path.GetFileName(windowsFile).Replace("20261211", "20261311")), "invalid stamp");
        Send(original, DiaryTransferSource.Android, time.AddMinutes(5));
        Equal(windowsFile, Latest(DiaryTransferSource.Windows), "The latest published Windows file is last in the inbox");
        Equal(2, ReadInbox(folder, DiaryTransferSource.Windows, []).Pending.Count,
            "Both published Windows files are available while staging files and unrelated names are ignored");

        using var changeFile = WindowsBackup.FromDiaryTransfer(ReadLatest(DiaryTransferSource.Windows));
        var change = phone.PreviewImport(changeFile).DiaryChanges.Single();
        Equal<double?>(125, change.Android.Grams, "The pending Android edit is shown");
        Equal<double?>(150, change.Windows.Grams, "The pending Windows edit is shown");
        Equal(1, phone.Import(changeFile, useTargets: false, choices: new Dictionary<Guid, WindowsDiaryChoice>
        {
            [change.TransferId] = new(change, UseWindows: true)
        }).UpdatedEntries, "The shared file applies the chosen Windows version");
        Equal(mobileEntry.Id, phone.ReadDay(day).Single().Id, "The reviewed entry retains its original local ID");
        Equal(1, phone.Import(changeFile, useTargets: false).AlreadyImported, "Checking again does not reapply the same file");

        var final = phone.ReadDiaryTransfer(day, day);
        Send(final, DiaryTransferSource.Android, time.AddMinutes(6));
        var returned = ReadLatest(DiaryTransferSource.Android);
        Equal(AndroidDiaryDisposition.AlreadyInWindows, importer.Preview(returned).Single().Disposition,
            "Windows recognizes the chosen version when it comes back");
        Equal(0, importer.Apply(returned, Ids(returned)).Added, "Neither side duplicates the entry");
        Equal("Dinner", final.Entries.Single().Meal, "The chosen meal is retained");
        Equal(150d, final.Entries.Single().Quantity, "The chosen portion is retained");

        string Send(AndroidDiaryFile file, DiaryTransferSource source, DateTimeOffset sent)
        {
            string path = Path.Combine(folder, SharedDiaryExchange.CreateFileName(source, sent));
            File.WriteAllBytes(path, Protect(file, source, passphrase));
            return path;
        }
        string? Latest(DiaryTransferSource source) => ReadInbox(folder, source, []).Pending.LastOrDefault()?.Location;
        AndroidDiaryFile ReadLatest(DiaryTransferSource source) => Unlock(File.ReadAllBytes(Latest(source)!), source, passphrase);
    }

    private static void CheckSharedDiaryInbox(string directory)
    {
        const string passphrase = "Shared inbox test phrase";
        var day = new DateOnly(2026, 12, 13);
        var sentAt = new DateTimeOffset(2026, 12, 13, 18, 25, 0, TimeSpan.FromHours(-5));
        string folder = Directory.CreateDirectory(Path.Combine(directory, "shared-inbox")).FullName;
        string windowsPath = Path.Combine(directory, "inbox-windows.sqlite");
        var phone = new DiaryStore(Path.Combine(directory, "inbox-android.sqlite"));
        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(windowsPath);

        var fixture = new DiaryStore(Path.Combine(directory, "inbox-fixture.sqlite"));
        fixture.Save(new MobileEntry(0, day, "Lunch", "Inbox soup", 100, 125, new(110, 6, 16, 4)));
        var diaryPayload = fixture.ReadDiaryTransfer(day, day);
        var targets = new DiaryTransferTargets(2050.25, 115, 220, null);
        var targetPayload = new AndroidDiaryFile(day, day, []) { Targets = targets };

        foreach (var source in new[] { DiaryTransferSource.Android, DiaryTransferSource.Windows })
        {
            // Write the newer file first so the inbox has to order the transfers itself.
            string targetPath = Publish(source, sentAt.AddMinutes(2), Protect(targetPayload, source, passphrase));
            byte[] diaryBytes = Protect(diaryPayload, source, passphrase);
            string diaryPath = Publish(source, sentAt, diaryBytes);
            Publish(source, sentAt.AddMinutes(3), diaryBytes);
            Publish(source, sentAt.AddMinutes(4), diaryBytes[..^1]);

            var inbox = Read();
            Equal(new SharedDiaryCheckResult(SharedDiaryNotice.UpdateAvailable, 2), inbox.CheckResult,
                "Two distinct pending files are counted even with an unreadable third file");
            Equal(1, inbox.Unreadable, "A partial upload is reported without hiding the usable files");
            Check(inbox.Pending.Select(item => item.Location).SequenceEqual([diaryPath, targetPath]),
                "The diary and targets file are ordered by send time and exact copies appear once");
            Equal(sentAt.ToUniversalTime(), inbox.Pending[0].SentAt, "The filename is parsed in UTC");

            var diaryItem = inbox.Pending[0];
            using (var input = File.OpenRead(diaryItem.Location))
                Throws<InvalidDataException>(() => SharedDiaryExchange.ReadSelected(input, diaryItem).Unlock(source, "wrong inbox passphrase"),
                    "A wrong passphrase leaves the update pending");
            Equal(2, Read().Pending.Count, "Browsing and failed unlocking do not consume either transfer");

            Apply(diaryItem);
            Equal(targetPath, Read().Pending.Single().Location, "Applying the diary and its receipt leaves only targets pending");
            Apply(diaryItem);
            Apply(inbox.Pending[1]);
            Equal(0, Read().Pending.Count, "Applying targets consumes their own receipt");
            if (source == DiaryTransferSource.Android)
            {
                Equal(1L, (long)Scalar(windows, "SELECT count(*) FROM entries;"), "Reopening the diary does not duplicate its Windows entry");
                Equal(targets, DiaryTargetStorage.Read(windows), "Windows applies the independently sent targets");
            }
            else
            {
                Equal(1, phone.ReadDay(day).Count, "Reopening the diary does not duplicate its Android entry");
                Equal(new DiaryTargets(2050.25, 115, 220, null), phone.ReadTargets(), "Android applies the independently sent targets");
            }

            File.WriteAllBytes(diaryPath, Protect(diaryPayload, source, passphrase));
            using (var input = File.OpenRead(diaryPath))
                Throws<InvalidDataException>(() => SharedDiaryExchange.ReadSelected(input, diaryItem),
                    "Opening a replaced file requires selecting the refreshed transfer");
            Equal(diaryPath, Read().Pending.Single().Location, "A same-name replacement is detected by exact bytes");

            SharedDiaryInbox Read() => ReadInbox(folder, source,
                source == DiaryTransferSource.Android ? importer.ReadReviewedSharedFiles() : phone.ReadReviewedSharedFiles());

            void Apply(SharedDiaryInboxItem item)
            {
                using var input = File.OpenRead(item.Location);
                var file = SharedDiaryExchange.ReadSelected(input, item).Unlock(source, passphrase);
                if (source == DiaryTransferSource.Android)
                {
                    var preview = importer.PreviewTransfer(file, item.Fingerprint);
                    importer.Apply(file, Ids(file), sharedFileFingerprint: item.Fingerprint, targetChoices: Choose(preview.Targets));
                }
                else
                {
                    using var backup = WindowsBackup.FromDiaryTransfer(file);
                    var preview = phone.PreviewImport(backup, item.Fingerprint);
                    var sections = file.Targets is null ? WindowsImportSections.Diary : WindowsImportSections.DailyTargets;
                    phone.Import(backup, useTargets: false, sections: sections, sharedFileFingerprint: item.Fingerprint,
                        targetChoices: Choose(preview.TargetChanges));
                }
            }
        }

        string Publish(DiaryTransferSource source, DateTimeOffset time, byte[] contents)
        {
            string path = Path.Combine(folder, SharedDiaryExchange.CreateFileName(source, time));
            File.WriteAllBytes(path, contents);
            return path;
        }

        static IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice> Choose(IEnumerable<TargetDiaryChange> changes) =>
            changes.ToDictionary(change => change.Kind, change => new TargetDiaryChoice(change, UseIncoming: true));
    }

    private static SharedDiaryInbox ReadInbox(string folder, DiaryTransferSource source, IEnumerable<string> reviewed) =>
        SharedDiaryExchange.ReadInbox(Directory.EnumerateFiles(folder).Select(path => new SharedDiaryCandidate(path, Path.GetFileName(path))),
            File.OpenRead, source, reviewed.ToHashSet(StringComparer.Ordinal));

    private static void CheckSharedFileReviews(string directory)
    {
        const string passphrase = "A shared file test passphrase";
        var day = new DateOnly(2026, 12, 11);
        string windowsPath = Path.Combine(directory, "receipt-windows.sqlite");
        var phone = new DiaryStore(Path.Combine(directory, "receipt-android.sqlite"));
        phone.Save(new MobileEntry(0, day, "Breakfast", "Oatmeal", 100, 123, new(100, 3, 19, 2)));
        phone.Save(new MobileEntry(0, day, "Dinner", "Soup", 200, 124, new(160, 5, 25, 4)));
        var original = phone.ReadDiaryTransfer(day, day);
        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(windowsPath);

        var bytes = Protect(original, DiaryTransferSource.Android, passphrase);
        var locked = ReadLocked(bytes);
        string fingerprint = locked.Fingerprint;
        Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), fingerprint,
            "The fingerprint represents the whole encrypted file");
        Equal(fingerprint, FingerprintFromProvider(bytes), "A background check reads the same fingerprint from a non-seekable provider");
        Equal(fingerprint, ReadLocked(bytes).Fingerprint, "Copying the same bytes leaves the fingerprint intact");
        var changed = (byte[])bytes.Clone();
        changed[^1] ^= 1;
        Check(fingerprint != ReadLocked(changed).Fingerprint, "Changing just the tag changes the fingerprint");
        Check(fingerprint != FingerprintFromProvider(changed), "The background check notices same-name replacements");
        Throws<InvalidDataException>(() => ReadLocked(changed).Unlock(DiaryTransferSource.Android, passphrase),
            "A tampered file cannot obtain a review record");
        Throws<InvalidDataException>(() => ReadLocked(bytes[..^1]), "A partial file cannot obtain a fingerprint");
        Throws<InvalidDataException>(() => FingerprintFromProvider(bytes[..^1]), "A provider's incomplete file cannot advertise an update");
        Throws<InvalidDataException>(() => FingerprintFromProvider([.. bytes, 0]), "Unexpected bytes invalidate an update");
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            using var input = new MemoryStream(bytes);
            Throws<OperationCanceledException>(() => EncryptedDiaryFile.ReadFingerprint(input, canceled.Token),
                "A background check honors cancellation");
            Equal(0L, input.Position, "Cancellation before the check leaves the file unread");
        }
        Throws<InvalidDataException>(() => locked.Unlock(DiaryTransferSource.Android, "wrong passphrase"),
            "Reading a fingerprint does not unlock the file");
        Check(!importer.HasReviewedSharedFile(fingerprint), "Windows has no receipt before authentication");
        var incoming = locked.Unlock(DiaryTransferSource.Android, passphrase);
        Check(importer.Preview(incoming, fingerprint).All(row => row.CanInclude), "Both foods still need an import");
        Check(!importer.HasReviewedSharedFile(fingerprint), "Previewing unimported foods does not mark the file reviewed");
        importer.Apply(incoming, new HashSet<Guid> { incoming.Entries[0].Id }, sharedFileFingerprint: fingerprint);
        Check(!importer.HasReviewedSharedFile(fingerprint), "A partial Windows selection leaves the file available for review");

        string windowsBefore = Path.Combine(directory, "receipt-windows-before.sqlite");
        using (var snapshot = Open(windowsBefore)) windows.BackupDatabase(snapshot);
        Execute(windows, """
            CREATE TRIGGER receipt_fail BEFORE INSERT ON entries WHEN new.name='Soup'
            BEGIN SELECT RAISE(ABORT, 'Test rollback'); END;
            """);
        Throws<SqliteException>(() => importer.Apply(incoming, Ids(incoming), sharedFileFingerprint: fingerprint),
            "A rollback prevents the receipt from being saved");
        Check(!importer.HasReviewedSharedFile(fingerprint), "The failed import left no receipt");
        Execute(windows, "DROP TRIGGER receipt_fail;");
        Equal(1, importer.Apply(incoming, Ids(incoming), sharedFileFingerprint: fingerprint).Added,
            "The remaining food can be imported on a repeat review");
        Check(new AndroidDiaryImport(windowsPath).HasReviewedSharedFile(fingerprint), "The completed Windows receipt survives reopening");
        Check(!new AndroidDiaryImport(windowsBefore).HasReviewedSharedFile(fingerprint), "A Windows snapshot has only its own review history");

        var repacked = ReadLocked(Protect(original, DiaryTransferSource.Android, passphrase));
        Check(!importer.HasReviewedSharedFile(repacked.Fingerprint), "A fresh export starts with a new fingerprint");
        Check(importer.Preview(repacked.Unlock(DiaryTransferSource.Android, passphrase), repacked.Fingerprint)
            .All(row => row.Disposition == AndroidDiaryDisposition.AlreadyInWindows), "The fresh export can authenticate as already present");
        Check(importer.HasReviewedSharedFile(repacked.Fingerprint), "An authenticated no-op Windows preview can be skipped next time");

        var unchanged = ReadLocked(Protect(importer.ReadForExport(day, day), DiaryTransferSource.Windows, passphrase));
        using (var present = WindowsBackup.FromDiaryTransfer(unchanged.Unlock(DiaryTransferSource.Windows, passphrase)))
            Equal(2, phone.PreviewImport(present, unchanged.Fingerprint).AlreadyImported, "An unchanged Windows file previews as present on Android");
        Check(phone.HasReviewedSharedFile(unchanged.Fingerprint), "Android remembers the authenticated no-op");

        using var before = new MemoryStream();
        phone.ExportBackup(before, directory, DateTimeOffset.UtcNow);
        Execute(windows, "UPDATE entries SET meal='Lunch', quantity=120 WHERE name='Oatmeal';");
        var revised = ReadLocked(Protect(importer.ReadForExport(day, day), DiaryTransferSource.Windows, passphrase));
        using var folderFile = WindowsBackup.FromDiaryTransfer(revised.Unlock(DiaryTransferSource.Windows, passphrase));
        var preview = phone.PreviewImport(folderFile, revised.Fingerprint);
        var change = preview.DiaryChanges.Single();
        phone.Import(folderFile, useTargets: false, sections: WindowsImportSections.Labs, sharedFileFingerprint: revised.Fingerprint);
        Check(!phone.HasReviewedSharedFile(revised.Fingerprint), "Skipping the diary leaves it eligible for review");
        Throws<DiaryReviewRequiredException>(() => phone.Import(folderFile, useTargets: false, sharedFileFingerprint: revised.Fingerprint),
            "Unreviewed edits cannot produce an Android receipt");
        Check(!phone.HasReviewedSharedFile(revised.Fingerprint), "Android has no receipt until the choice is applied");
        Equal(1, phone.Import(folderFile, useTargets: false, choices: new Dictionary<Guid, WindowsDiaryChoice>
            { [change.TransferId] = new(change, UseWindows: false) }, sharedFileFingerprint: revised.Fingerprint).KeptAndroid,
            "Keeping the Android version completes the review");
        Check(phone.HasReviewedSharedFile(revised.Fingerprint), "Android can skip the passphrase on an exact repeat");
        Equal<double?>(100, phone.ReadDay(day).Single(entry => entry.Name == "Oatmeal").Grams, "The chosen local portion was preserved");

        using var after = new MemoryStream();
        phone.ExportBackup(after, directory, DateTimeOffset.UtcNow);
        var priorBackup = Restore(before, "receipt-android-before.sqlite");
        var currentBackup = Restore(after, "receipt-android-after.sqlite");
        Check(priorBackup.HasReviewedSharedFile(unchanged.Fingerprint) && !priorBackup.HasReviewedSharedFile(revised.Fingerprint),
            "An older Android backup does not carry a future receipt");
        Check(currentBackup.HasReviewedSharedFile(revised.Fingerprint), "An Android backup preserves the receipt with the matching diary");

        DiaryStore Restore(Stream archive, string name)
        {
            archive.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
            var restored = new DiaryStore(Path.Combine(directory, name));
            restored.RestoreAndroidBackup(backup, directory, null);
            return restored;
        }
    }

    private static void CheckWaterExchange(string directory)
    {
        const string passphrase = "Water transfer test passphrase";
        var day = new DateOnly(2026, 12, 12);
        string date = ReportRange.Key(day);
        var phone = new DiaryStore(Path.Combine(directory, "water-android.sqlite"));
        phone.SaveWater(new(0, day, 300, 480));
        phone.SaveWater(new(0, day, 575, 600));
        phone.SaveWater(new(0, day.AddDays(-1), 500, 450));

        string path = Path.Combine(directory, "water-windows.sqlite");
        using var windows = Open(path);
        CreateWindowsTables(windows);
        Execute(windows, "CREATE TABLE daily(day TEXT PRIMARY KEY, water INTEGER NOT NULL DEFAULT 0);");
        Execute(windows, $"INSERT INTO daily VALUES('{date}', 2);");
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(path);

        var original = phone.ReadDiaryTransfer(day, day, includeDailyDetails: true);
        var outgoing = ReadLocked(Protect(original, DiaryTransferSource.Android, passphrase));
        var incoming = outgoing.Unlock(DiaryTransferSource.Android, passphrase);
        Equal(0, incoming.Entries.Length, "A water-only diary is a complete exchange");
        Equal(new DiaryTransferWater(day, 875), incoming.Water.Single(), "Encryption preserves millilitres and the selected dates");
        Throws<InvalidDataException>(() => Protect(incoming with { Water = [incoming.Water[0], incoming.Water[0]] },
            DiaryTransferSource.Android, passphrase), "A file must have at most one water total for a date");
        Throws<InvalidDataException>(() => Protect(incoming with { Water = [new(day, -1)] },
            DiaryTransferSource.Android, passphrase), "A negative daily total is invalid");

        importer.Preview(incoming, out var firstReview, outgoing.Fingerprint);
        Equal(new WaterDiaryChange(day, 500, 875), firstReview.Single(), "Windows converts previous whole cups for the comparison");
        Check(!importer.HasReviewedSharedFile(outgoing.Fingerprint), "A pending water choice keeps the shared alert active");
        importer.Apply(incoming, Ids(incoming), sharedFileFingerprint: outgoing.Fingerprint);
        Check(!importer.HasReviewedSharedFile(outgoing.Fingerprint), "Leaving water out of an import leaves the file pending");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(incoming, Ids(incoming), includeWater: true),
            "Windows requires a choice before replacing a water total");

        Execute(windows, "UPDATE daily SET water = 3;");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(incoming, Ids(incoming), includeWater: true,
            waterChoices: Choose(firstReview, true)), "A newer local water edit invalidates an open Windows review");
        importer.Preview(incoming, out var latestReview, outgoing.Fingerprint);
        Equal(1, importer.Apply(incoming, Ids(incoming), sharedFileFingerprint: outgoing.Fingerprint,
            includeWater: true, waterChoices: Choose(latestReview, true)).WaterUpdated, "Windows applies the reviewed amount once");
        Equal(875L, DiaryWaterStorage.ReadDay(windows, null, date), "Windows retains every millilitre");
        Check(importer.HasReviewedSharedFile(outgoing.Fingerprint), "A completed water-only review is remembered");
        importer.Preview(incoming, out var repeat);
        Equal(0, repeat.Length, "The same incoming total requires no further change");

        string windowsCopy = Path.Combine(directory, "water-windows-copy.sqlite");
        using (var snapshot = Open(windowsCopy)) windows.BackupDatabase(snapshot);
        var restoredWindows = new AndroidDiaryImport(windowsCopy);
        Equal(875L, restoredWindows.ReadForExport(day, day).Water.Single().Millilitres,
            "The Windows backup preserves the exact amount");
        Check(restoredWindows.HasReviewedSharedFile(outgoing.Fingerprint), "The Windows backup keeps its matching review history");

        Execute(windows, "UPDATE daily SET water = water + 1;");
        var returning = ReadLocked(Protect(importer.ReadForExport(day, day), DiaryTransferSource.Windows, passphrase));
        using var fromWindows = WindowsBackup.FromDiaryTransfer(returning.Unlock(DiaryTransferSource.Windows, passphrase));
        Equal<DateOnly?>(day, fromWindows.FirstDay, "Android shows the date for a water-only file");
        var androidReview = phone.PreviewImport(fromWindows, returning.Fingerprint).WaterChanges;
        Equal(new WaterDiaryChange(day, 875, 1125), androidReview.Single(), "Adding a Windows cup preserves the fractional amount");
        phone.Import(fromWindows, useTargets: false, sharedFileFingerprint: returning.Fingerprint);
        Check(!phone.HasReviewedSharedFile(returning.Fingerprint), "Previewing or skipping water is not a completed Android review");
        Equal(1, phone.Import(fromWindows, useTargets: false, sections: WindowsImportSections.Water,
            sharedFileFingerprint: returning.Fingerprint, waterChoices: Choose(androidReview, false)).WaterKept,
            "Android can keep its own amount");
        Equal(2, phone.ReadWaterDay(day).Entries.Count, "Keeping the Android total preserves both original drinking times");
        Check(phone.HasReviewedSharedFile(returning.Fingerprint), "Keeping the local amount completes the exact file review");

        Execute(windows, "UPDATE daily SET water = water + 1;");
        var corrected = ReadLocked(Protect(importer.ReadForExport(day, day), DiaryTransferSource.Windows, passphrase));
        using var correctedFile = WindowsBackup.FromDiaryTransfer(corrected.Unlock(DiaryTransferSource.Windows, passphrase));
        var unmodifiedReview = phone.PreviewImport(correctedFile).WaterChanges;
        phone.SaveWater(new(0, day, 50, 660));
        Throws<DiaryReviewRequiredException>(() => phone.Import(correctedFile, useTargets: false, sections: WindowsImportSections.Water,
            waterChoices: Choose(unmodifiedReview, true)), "A newer Android water edit invalidates an open review");
        var correctedReview = phone.PreviewImport(correctedFile).WaterChanges;
        Equal(1, phone.Import(correctedFile, useTargets: false, sections: WindowsImportSections.Water,
            sharedFileFingerprint: corrected.Fingerprint, waterChoices: Choose(correctedReview, true)).WaterUpdated,
            "Android applies the selected Windows amount as a daily total");
        var total = phone.ReadWaterDay(day).Entries.Single();
        Check(total is { IsDailyTotal: true, Millilitres: 1375 }, "Android shows the imported amount without inventing a drinking time");
        var dashboardMinus = phone.StepWater(day, false, new TimeOnly(9, 30), phone.ReadWaterDay(day))!;
        Check(dashboardMinus.After.Entries.Single() is { IsDailyTotal: true, Millilitres: 1125 } &&
            phone.UndoWaterStep(dashboardMinus) && phone.ReadWaterDay(day).Entries.Single() == total,
            "Dashboard minus and undo preserve a Windows total without inventing a water entry");
        Equal(0, phone.PreviewImport(correctedFile).WaterChanges.Count, "The received amount never adds to the same day's total twice");

        using var androidCopy = new MemoryStream();
        phone.ExportBackup(androidCopy, directory, DateTimeOffset.UtcNow);
        androidCopy.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(androidCopy, directory);
        var restoredPhone = new DiaryStore(Path.Combine(directory, "water-android-copy.sqlite"));
        restoredPhone.RestoreAndroidBackup(backup, directory, null);
        Equal(1375L, restoredPhone.ReadWaterDay(day).Millilitres, "Android restores the exact daily water amount from backup");
        Check(restoredPhone.HasReviewedSharedFile(corrected.Fingerprint), "The Android backup preserves the completed water review");

        var foodOnly = ReadLocked(Protect(phone.ReadDiaryTransfer(day, day), DiaryTransferSource.Android, passphrase))
            .Unlock(DiaryTransferSource.Android, passphrase);
        Equal(0, foodOnly.Water.Length, "Older food-only files carry no water values");
        importer.Apply(foodOnly, Ids(foodOnly));
        Equal(1375L, DiaryWaterStorage.ReadDay(windows, null, date), "A food-only transfer leaves the Windows amount intact");

        phone.DeleteWater(total);
        var cleared = phone.ReadDiaryTransfer(day, day, includeDailyDetails: true);
        Equal(new DiaryTransferWater(day, 0), cleared.Water.Single(), "Deleting the last water amount publishes an explicit zero");
        importer.Preview(cleared, out var clearedReview);
        importer.Apply(cleared, Ids(cleared), includeWater: true, waterChoices: Choose(clearedReview, true));
        Equal(0L, DiaryWaterStorage.ReadDay(windows, null, date), "Windows applies an explicit zero instead of treating it as missing");
        var previousDay = day.AddDays(-1);
        phone.DeleteWater(phone.ReadWaterDay(previousDay).Entries.Single());
        Equal(new DiaryTransferWater(previousDay, 0), phone.ReadDiaryTransfer(previousDay, previousDay, includeDailyDetails: true).Water.Single(),
            "Removing the last locally logged drink also records an explicit zero");

        static IReadOnlyDictionary<DateOnly, WaterDiaryChoice> Choose(IEnumerable<WaterDiaryChange> changes, bool useIncoming) =>
            changes.ToDictionary(change => change.Day, change => new WaterDiaryChoice(change, useIncoming));
    }

    private static void CheckNoteExchange(string directory)
    {
        const string passphrase = "Diary note transfer test passphrase";
        var day = new DateOnly(2026, 12, 12);
        string key = ReportRange.Key(day);
        const string original = "Morning ☀\n\n  Lunch notes\nDinner";
        const string windowsEdit = "Windows revision\nSecond line";
        var phone = new DiaryStore(Path.Combine(directory, "notes-android.sqlite"));
        phone.SaveDiaryNote(day, original.Replace("\n", "\r\n", StringComparison.Ordinal));
        phone.SaveDiaryNote(day.AddDays(-1), "Outside the date range");
        phone.SaveDiaryNote(day.AddDays(1), "");
        Equal(0, phone.ReadDiaryTransfer(day.AddDays(1), day.AddDays(1), includeDailyDetails: true).Notes.Length,
            "Saving a blank untouched note does not advertise a deletion");

        string path = Path.Combine(directory, "notes-windows.sqlite");
        using var windows = Open(path);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(path);

        var outgoing = FromPhone();
        var received = outgoing.Unlock(DiaryTransferSource.Android, passphrase);
        Equal(0, received.Entries.Length + received.Water.Length, "A note-only file is valid");
        Equal(new DiaryTransferNote(day, original), received.Notes.Single(), "Notes keep indentation and line breaks within the selected dates");
        Throws<InvalidDataException>(() => Protect(received with { Notes = [received.Notes[0], received.Notes[0]] },
            DiaryTransferSource.Android, passphrase), "A file cannot contain two notes for the same date");
        Throws<InvalidDataException>(() => Protect(received with { Notes = [new(day, new string('a', DiaryNoteTransfer.MaxLength + 1))] },
            DiaryTransferSource.Android, passphrase), "A note larger than the editor limit is rejected");
        importer.Preview(received, out _, out var preview, outgoing.Fingerprint);
        Equal(new DiaryNoteChange(day, null, original), preview.Single(), "Windows previews a previously unused note");
        importer.Apply(received, Ids(received), sharedFileFingerprint: outgoing.Fingerprint);
        Check(!importer.HasReviewedSharedFile(outgoing.Fingerprint), "Skipping notes leaves the file available for review");
        WriteWindows("Unrelated Windows draft");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(received, Ids(received), includeNotes: true,
            noteChoices: Choose(preview, true)), "An intervening desktop edit requires a new decision");
        importer.Preview(received, out _, out preview, outgoing.Fingerprint);
        Equal(1, importer.Apply(received, Ids(received), sharedFileFingerprint: outgoing.Fingerprint,
            includeNotes: true, noteChoices: Choose(preview, true)).NotesUpdated, "Windows applies the selected Android note");
        Equal(original, DiaryNoteStorage.ReadDay(windows, null, key), "Windows stores the exact Android note");
        Check(importer.HasReviewedSharedFile(outgoing.Fingerprint), "Windows remembers a completed note review");
        importer.Preview(received, out _, out preview, outgoing.Fingerprint);
        Equal(0, preview.Length, "Reopening the same content needs no new choice");

        WriteWindows(windowsEdit.Replace("\n", "\r\n", StringComparison.Ordinal));
        var fromWindows = FromWindows();
        using var windowsFile = WindowsBackup.FromDiaryTransfer(fromWindows.Unlock(DiaryTransferSource.Windows, passphrase));
        Equal<DateOnly?>(day, windowsFile.FirstDay, "Android shows the date for a note-only file");
        var androidPreview = phone.PreviewImport(windowsFile, fromWindows.Fingerprint).NoteChanges;
        Equal(new DiaryNoteChange(day, original, windowsEdit), androidPreview.Single(), "Android compares the local and incoming text");
        phone.SaveDiaryNote(day, original + "\nLocal edit");
        Throws<DiaryReviewRequiredException>(() => phone.Import(windowsFile, useTargets: false, sections: WindowsImportSections.Notes,
            noteChoices: Choose(androidPreview, true)), "An intervening Android edit requires a new decision");
        androidPreview = phone.PreviewImport(windowsFile, fromWindows.Fingerprint).NoteChanges;
        Equal(1, phone.Import(windowsFile, useTargets: false, sections: WindowsImportSections.Notes,
            sharedFileFingerprint: fromWindows.Fingerprint, noteChoices: Choose(androidPreview, true)).NotesUpdated,
            "Android applies the selected Windows edit");
        Equal(windowsEdit, FromPhone().Unlock(DiaryTransferSource.Android, passphrase).Notes.Single().Text, "The edited text makes a complete round trip");
        Equal(0, phone.PreviewImport(windowsFile).NoteChanges.Count, "Line-ending differences do not create repeated conflicts");
        Check(phone.HasReviewedSharedFile(fromWindows.Fingerprint), "Android remembers the completed review");

        using var backupStream = new MemoryStream();
        phone.ExportBackup(backupStream, directory, DateTimeOffset.UtcNow);
        var restored = Restore(backupStream, "notes-restored.sqlite");
        Equal(windowsEdit, restored.ReadDiaryTransfer(day, day, includeDailyDetails: true).Notes.Single().Text,
            "An Android backup restores the multiline note");
        Check(restored.HasReviewedSharedFile(fromWindows.Fingerprint), "An Android backup restores its matching review history");

        var oldFile = ReadLocked(Protect(new AndroidDiaryFile(day, day, []) { Water = [new(day, 500)] },
            DiaryTransferSource.Windows, passphrase));
        using var older = WindowsBackup.FromDiaryTransfer(oldFile.Unlock(DiaryTransferSource.Windows, passphrase));
        Equal(0, phone.PreviewImport(older).NoteChanges.Count, "An older water export carries no note changes");
        phone.Import(older, useTargets: false);
        Equal(windowsEdit, FromPhone().Unlock(DiaryTransferSource.Android, passphrase).Notes.Single().Text, "Older exports preserve the note");

        phone.SaveDiaryNote(day, " ");
        var cleared = FromPhone().Unlock(DiaryTransferSource.Android, passphrase);
        Equal(new DiaryTransferNote(day, ""), cleared.Notes.Single(), "Clearing on Android publishes an explicit empty note");
        importer.Preview(cleared, out _, out var clearReview);
        importer.Apply(cleared, Ids(cleared), includeNotes: true, noteChoices: Choose(clearReview, true));
        Equal("", DiaryNoteStorage.ReadDay(windows, null, key), "Windows applies the reviewed clearing");
        string windowsBackup = Path.Combine(directory, "notes-windows-backup.sqlite");
        using (var snapshot = Open(windowsBackup)) windows.BackupDatabase(snapshot);
        Equal(new DiaryTransferNote(day, ""), new AndroidDiaryImport(windowsBackup).ReadForExport(day, day).Notes.Single(),
            "Windows backups preserve explicit clears");

        phone.SaveDiaryNote(day, "New Android note");
        var windowsClear = FromWindows();
        using var deleted = WindowsBackup.FromDiaryTransfer(windowsClear.Unlock(DiaryTransferSource.Windows, passphrase));
        var clearOnPhone = phone.PreviewImport(deleted).NoteChanges;
        phone.Import(deleted, useTargets: false, sections: WindowsImportSections.Notes, sharedFileFingerprint: windowsClear.Fingerprint,
            noteChoices: Choose(clearOnPhone, true));
        Equal("", FromPhone().Unlock(DiaryTransferSource.Android, passphrase).Notes.Single().Text, "Android applies an explicit clear from Windows");
        using var deletedBackup = new MemoryStream();
        phone.ExportBackup(deletedBackup, directory, DateTimeOffset.UtcNow);
        Equal("", Restore(deletedBackup, "notes-cleared-restored.sqlite").ReadDiaryTransfer(day, day, includeDailyDetails: true).Notes.Single().Text,
            "Android backups preserve explicit clears");

        EncryptedDiaryFile.LockedDiary FromPhone() =>
            ReadLocked(Protect(phone.ReadDiaryTransfer(day, day, includeDailyDetails: true), DiaryTransferSource.Android, passphrase));

        EncryptedDiaryFile.LockedDiary FromWindows() =>
            ReadLocked(Protect(importer.ReadForExport(day, day), DiaryTransferSource.Windows, passphrase));

        void WriteWindows(string text)
        {
            using var transaction = windows.BeginTransaction();
            DiaryNoteStorage.WriteDay(transaction, key, text);
            transaction.Commit();
        }

        DiaryStore Restore(Stream archive, string name)
        {
            archive.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
            var copy = new DiaryStore(Path.Combine(directory, name));
            copy.RestoreAndroidBackup(backup, directory, null);
            return copy;
        }

        static IReadOnlyDictionary<DateOnly, DiaryNoteChoice> Choose(IEnumerable<DiaryNoteChange> changes, bool useIncoming) =>
            changes.ToDictionary(change => change.Day, change => new DiaryNoteChoice(change, useIncoming));
    }

    private static void CheckWeightExchange(string directory)
    {
        const string passphrase = "Weight transfer test passphrase";
        var day = new DateOnly(2026, 12, 12);
        var nextDay = day.AddDays(1);
        var kilos = new DiaryTransferWeight(day, new(79.125, "kg"));
        var pounds = new DiaryTransferWeight(nextDay, new(176.5, "lb"));
        var cleared = new DiaryTransferWeight(day, null);
        var phone = new DiaryStore(Path.Combine(directory, "weights-android.sqlite"));
        phone.SaveWeight(new(day.AddDays(-1), 80, WeightUnit.Kilograms));
        phone.SaveWeight(new(day, 79.125, WeightUnit.Kilograms));
        phone.SaveWeight(new(nextDay, 176.5, WeightUnit.Pounds));
        phone.DeleteWeight(nextDay.AddDays(1));

        string path = Path.Combine(directory, "weights-windows.sqlite");
        using var windows = Open(path);
        CreateWindowsTables(windows);
        Execute(windows, "CREATE TABLE checkins (day TEXT PRIMARY KEY, weight REAL, steps INTEGER, note TEXT NOT NULL DEFAULT '');");
        Execute(windows, "INSERT INTO checkins VALUES('2026-12-12', 175.5, 2500, 'Check-in note');");
        Execute(windows, "CREATE TABLE checkin_symptoms(day TEXT PRIMARY KEY, fatigue INTEGER); INSERT INTO checkin_symptoms VALUES('2026-12-12', 1);");
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(path);
        Equal(new DiaryTransferWeight(day, new(175.5, "lb")), importer.ReadForExport(day, day).Weights.Single(),
            "Windows exports legacy weigh-ins as pounds");

        var outgoing = FromPhone();
        var received = outgoing.Unlock(DiaryTransferSource.Android, passphrase);
        Check(received.HasContents && received.Entries.Length + received.Water.Length + received.Notes.Length == 0,
            "Weight check-ins can be exchanged without other diary sections");
        Check(received.Weights.SequenceEqual([kilos, pounds]), "Encryption preserves both units and excludes dates outside the range");
        foreach (var invalid in new[] { new DiaryWeight(75, "g"), new DiaryWeight(0, "lb"), new DiaryWeight(double.NaN, "kg") })
            Throws<InvalidDataException>(() => Protect(received with { Weights = [new(day, invalid)] },
                DiaryTransferSource.Android, passphrase), "Invalid weight amounts and units are rejected");
        Throws<InvalidDataException>(() => Protect(received with { Weights = [kilos, kilos] }, DiaryTransferSource.Android, passphrase),
            "Only one weigh-in per date is allowed");

        var review = importer.PreviewTransfer(received, outgoing.Fingerprint).Weights;
        Equal(new WeightDiaryChange(new(day, new(175.5, "lb")), kilos), review[0], "Windows compares the exact values and their source units");
        Equal(new WeightDiaryChange(null, pounds), review[1], "A new check-in has no Windows value to replace");
        importer.Apply(received, Ids(received), sharedFileFingerprint: outgoing.Fingerprint);
        Check(!importer.HasReviewedSharedFile(outgoing.Fingerprint), "Leaving weights out of the import leaves their review pending");
        Execute(windows, "UPDATE checkins SET weight = 178.25 WHERE day = '2026-12-12';");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(received, Ids(received), weightChoices: Choose(review, true)),
            "Windows requires a fresh review when the local weight has changed");
        review = importer.PreviewTransfer(received).Weights;
        Equal(2, importer.Apply(received, Ids(received), sharedFileFingerprint: outgoing.Fingerprint,
            weightChoices: Choose(review, true)).WeightsUpdated, "Windows saves a weight for each reviewed date");
        Equal(WeightDiaryTransfer.AmountIn(79.125, "kg", "lb"), (double)Scalar(windows, "SELECT weight FROM checkins WHERE day = '2026-12-12';"),
            "The Windows check-in and weight graph read pounds");
        Equal("2500:Check-in note:1", (string)Scalar(windows, "SELECT steps || ':' || note || ':' || fatigue FROM checkins JOIN checkin_symptoms USING(day);"),
            "Importing weight preserves other fields from the check-in");
        Execute(windows, "UPDATE checkins SET weight = weight, steps = 2700 WHERE day = '2026-12-12';");
        Check(importer.ReadForExport(day, nextDay).Weights.SequenceEqual([kilos, pounds]),
            "The original unit and precision survive an unrelated edit and a round trip");
        Equal(0, importer.PreviewTransfer(received).Weights.Length, "Repeated measurements match existing Windows records");
        Check(importer.HasReviewedSharedFile(outgoing.Fingerprint), "A completed weight review is remembered");

        Execute(windows, "UPDATE checkins SET weight = 174.75 WHERE day = '2026-12-12';");
        var corrected = new DiaryTransferWeight(day, new(174.75, "lb"));
        var returning = FromWindows();
        using var windowsFile = WindowsBackup.FromDiaryTransfer(returning.Unlock(DiaryTransferSource.Windows, passphrase));
        Equal<DateOnly?>(day, windowsFile.FirstDay, "Weight-only data supplies the preview date");
        var phoneReview = phone.PreviewImport(windowsFile, returning.Fingerprint).WeightChanges;
        Equal(new WeightDiaryChange(kilos, corrected), phoneReview.Single(), "A Windows weight edit is now in pounds");
        phone.SaveWeight(new(day, 79.5, WeightUnit.Kilograms));
        Throws<DiaryReviewRequiredException>(() => phone.Import(windowsFile, useTargets: false, sections: WindowsImportSections.Weights,
            weightChoices: Choose(phoneReview, true)), "Android requires a fresh review when the local weight has changed");
        phoneReview = phone.PreviewImport(windowsFile, returning.Fingerprint).WeightChanges;
        Equal(1, phone.Import(windowsFile, useTargets: false, sections: WindowsImportSections.Weights,
            sharedFileFingerprint: returning.Fingerprint, weightChoices: Choose(phoneReview, false)).WeightsKept,
            "Android can keep its current weight");
        Check(phone.HasReviewedSharedFile(returning.Fingerprint), "Keeping Android's version completes the shared review");
        Equal(1, phone.Import(windowsFile, useTargets: false, sections: WindowsImportSections.Weights,
            weightChoices: Choose(phoneReview, true)).WeightsUpdated, "Android can apply the correction from the file later");
        var androidWeight = new WeightCheckIn(day, 174.75, WeightUnit.Pounds);
        Equal(androidWeight, phone.ReadCheckInDay(day).Weight, "Android check-ins read the imported weight");
        Check(phone.ReadWeekCheckIns(day).Weights.Contains(androidWeight), "The imported weight feeds Android Progress");
        Equal(0, phone.PreviewImport(windowsFile).WeightChanges.Count, "Importing the same weight twice creates no duplicates");

        var old = Unlock(Protect(new AndroidDiaryFile(day, day, []) { Notes = [new(day, "Earlier diary file")] },
            DiaryTransferSource.Windows, passphrase), DiaryTransferSource.Windows, passphrase);
        using var older = WindowsBackup.FromDiaryTransfer(old);
        Equal(0, phone.PreviewImport(older).WeightChanges.Count, "Earlier diary files have no weight changes");
        Equal(0, importer.PreviewTransfer(old).Weights.Length, "Windows can open earlier diary files without altering weight");

        phone.DeleteWeight(day);
        var phoneClear = FromPhone().Unlock(DiaryTransferSource.Android, passphrase);
        Equal(cleared, phoneClear.Weights[0], "An Android deletion survives encryption as an explicit clear");
        importer.Apply(phoneClear, Ids(phoneClear), weightChoices: Choose(importer.PreviewTransfer(phoneClear).Weights, true));
        Equal(DBNull.Value, Scalar(windows, "SELECT weight FROM checkins WHERE day = '2026-12-12';"), "Windows removes the weight by choice");
        Equal(2700L, (long)Scalar(windows, "SELECT steps FROM checkins WHERE day = '2026-12-12';"), "The weight clear keeps other check-in fields");

        string windowsBackup = Path.Combine(directory, "weights-windows-backup.sqlite");
        using (var snapshot = Open(windowsBackup)) windows.BackupDatabase(snapshot);
        Check(new AndroidDiaryImport(windowsBackup).ReadForExport(day, nextDay).Weights.SequenceEqual([cleared, pounds]),
            "A Windows backup preserves both weigh-ins and explicit clears");

        phone.SaveWeight(new(day, 79, WeightUnit.Kilograms));
        using var windowsClear = WindowsBackup.FromDiaryTransfer(FromWindows().Unlock(DiaryTransferSource.Windows, passphrase));
        phone.Import(windowsClear, useTargets: false, sections: WindowsImportSections.Weights,
            weightChoices: Choose(phone.PreviewImport(windowsClear).WeightChanges, true));
        Check(phone.ReadCheckInDay(day).Weight is null && !phone.ReadWeekCheckIns(day).Weights.Any(weight => weight.Day == day),
            "Applying the Windows clear also removes the record from Android Progress");
        using var backupStream = new MemoryStream();
        phone.ExportBackup(backupStream, directory, DateTimeOffset.UtcNow);
        backupStream.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(backupStream, directory);
        var restored = new DiaryStore(Path.Combine(directory, "weights-android-backup.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        Check(restored.ReadDiaryTransfer(day, nextDay, includeDailyDetails: true).Weights.SequenceEqual([cleared, pounds]),
            "An Android backup preserves both weigh-ins and explicit clears");
        Check(restored.HasReviewedSharedFile(returning.Fingerprint), "An Android backup preserves the shared review receipt");

        EncryptedDiaryFile.LockedDiary FromPhone() =>
            ReadLocked(Protect(phone.ReadDiaryTransfer(day, nextDay.AddDays(1), includeDailyDetails: true), DiaryTransferSource.Android, passphrase));

        EncryptedDiaryFile.LockedDiary FromWindows() =>
            ReadLocked(Protect(importer.ReadForExport(day, day), DiaryTransferSource.Windows, passphrase));

        static IReadOnlyDictionary<DateOnly, WeightDiaryChoice> Choose(IEnumerable<WeightDiaryChange> changes, bool useIncoming) =>
            changes.ToDictionary(change => change.Day, change => new WeightDiaryChoice(change, useIncoming));
    }

    private static void CheckActivityExchange(string directory)
    {
        const string passphrase = "Activity diary test passphrase";
        var day = new DateOnly(2026, 12, 12);
        var after = day.AddDays(1);
        string mobilePath = Path.Combine(directory, "activity-android.sqlite");
        var phone = new DiaryStore(mobilePath);
        phone.ReadCheckInDay(day);
        using (var previous = Open(mobilePath))
            Execute(previous, """
                DROP TABLE activity_diary_transfer;
                DROP TABLE activity_checkins;
                CREATE TABLE activity_checkins(id INTEGER PRIMARY KEY AUTOINCREMENT,day TEXT NOT NULL,
                    name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 80),minutes INTEGER NOT NULL CHECK(minutes BETWEEN 1 AND 1440));
                CREATE INDEX activity_checkins_day ON activity_checkins(day);
                INSERT INTO activity_checkins VALUES (13, '2026-12-11', 'Prior walk', 14), (90, '2026-12-11', 'Removed before upgrade', 12);
                DELETE FROM activity_checkins WHERE id = 90;
                PRAGMA user_version = 22;
                """);
        Equal(new ActivityCheckIn(13, day.AddDays(-1), "Prior walk", 14), phone.ReadCheckInDay(day.AddDays(-1)).Activities.Single(),
            "The v22 migration keeps older activities and their local IDs");
        phone.SaveActivity(new(0, day, "Walk", 20.5));
        phone.SaveActivity(new(0, day, "Walk", 20.5));
        Check(phone.ReadCheckInDay(day).Activities.All(activity => activity.Id > 90), "Migration keeps the activity ID sequence");

        string windowsPath = Path.Combine(directory, "activity-windows.sqlite");
        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        Execute(windows, """
            CREATE TABLE exercises(id INTEGER PRIMARY KEY,day TEXT NOT NULL,name TEXT NOT NULL,minutes REAL NOT NULL,calories REAL NOT NULL);
            INSERT INTO exercises VALUES (1, '2026-12-12', 'Cycle', 36.75, 285.125), (2, '2026-12-13', 'Cool down', 0.75, 0);
            """);
        AndroidDiaryImport.CreateTable(windows);
        Execute(windows, """
            UPDATE exercises SET energy_method = 'met', estimate_met = 4.8, estimate_weight = 176.25 WHERE id = 1;
            UPDATE exercises SET energy_method = 'device-active' WHERE id = 2;
            """);
        var importer = new AndroidDiaryImport(windowsPath);
        var phoneFile = Locked(phone.ReadDiaryTransfer(day, after, includeDailyDetails: true), DiaryTransferSource.Android);
        var outgoing = phoneFile.Unlock(DiaryTransferSource.Android, passphrase);
        Check(outgoing.HasContents && outgoing.Entries.Length == 0 && outgoing.Activities.Length == 2,
            "Two same-day sessions can make an activity-only encrypted file");
        Equal(2, outgoing.Activities.Select(activity => activity.Id).Distinct().Count(), "Identical activities retain distinct transfer IDs");
        Check(outgoing.Activities.All(activity => activity.Value == new DiaryActivity("Walk", 20.5)),
            "The export preserves fractional minutes and missing energy");
        Check(phone.ReadDiaryTransfer(day, after).Activities.Length == 0, "The legacy food export excludes activity data");
        Check(outgoing.Activities.SequenceEqual(phone.ReadDiaryTransfer(day, after, includeDailyDetails: true).Activities),
            "A repeat export keeps the same session IDs and only the chosen dates");
        foreach (var invalid in new[] { new DiaryActivity("Walk", 0), new DiaryActivity("Walk", 20, new(double.NaN, "met")),
                     new DiaryActivity("Walk", 20, new(0, ActivityDiaryTransfer.UnavailableEnergy)) })
            Throws<InvalidDataException>(() => Protect(outgoing with { Activities = [outgoing.Activities[0] with { Value = invalid }] },
                DiaryTransferSource.Android, passphrase), "Invalid duration or energy cannot travel in an activity record");
        Throws<InvalidDataException>(() => Protect(outgoing with { Activities = [outgoing.Activities[0], outgoing.Activities[0]] },
            DiaryTransferSource.Android, passphrase), "A file cannot contain two versions of the same session ID");

        var preview = importer.PreviewTransfer(outgoing, phoneFile.Fingerprint).Activities;
        importer.Apply(outgoing, Ids(outgoing), sharedFileFingerprint: phoneFile.Fingerprint);
        Check(!importer.HasReviewedSharedFile(phoneFile.Fingerprint), "Skipping activity leaves the Windows review pending");
        Equal(2, importer.Apply(outgoing, Ids(outgoing), sharedFileFingerprint: phoneFile.Fingerprint,
            activityChoices: Choose(preview, true)).ActivitiesUpdated, "Windows applies the two chosen sessions");
        Equal(0, importer.PreviewTransfer(outgoing).Activities.Length, "Matching session IDs make a repeat import a no-op");
        Check(importer.HasReviewedSharedFile(phoneFile.Fingerprint), "The exact reviewed activity file is acknowledged");
        Equal(2L, (long)Scalar(windows, "SELECT count(*) FROM exercises WHERE name = 'Walk' AND energy_method = 'unavailable';"),
            "Windows stores duration-only exercises as missing energy");
        var report = DiaryReport.Read(windows, new(day, after), "calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium");
        Check(report.Day(day) is { ExerciseMinutes: 77.75, ExerciseCalories: 285.125, ActiveCalories: 285.125 },
            "Windows reports show duration from all sessions and energy from recorded calories");
        Check(new Exercise(0, "Walk", 20.5, 0) { Method = ActivityDiaryTransfer.UnavailableEnergy }.LoggedCalories is null,
            "The desktop exercise log displays unavailable calories as missing");

        var returnFile = FromWindows();
        using var received = WindowsBackup.FromDiaryTransfer(returnFile.Unlock(DiaryTransferSource.Windows, passphrase));
        var changes = phone.PreviewImport(received, returnFile.Fingerprint).ActivityChanges;
        Equal(2, changes.Count, "The return file offers only the two new Windows sessions");
        Equal(2, phone.Import(received, useTargets: false, sections: WindowsImportSections.Activities,
            sharedFileFingerprint: returnFile.Fingerprint, activityChoices: Choose(changes, true)).ActivitiesUpdated,
            "Android applies both chosen Windows sessions");
        var cycle = phone.ReadCheckInDay(day).Activities.Single(activity => activity.Name == "Cycle");
        Equal(new DiaryActivityEnergy(285.125, "met", Weight: 176.25, Met: 4.8), cycle.Energy, "Android preserves the recorded calories and estimation basis");
        Equal(0d, phone.ReadCheckInDay(after).Activities.Single().Energy!.Calories, "An explicitly recorded zero stays different from missing energy");
        Equal(77.75, phone.ReadCheckInDay(day).ActivityMinutes, "Android Check-ins keep the exact minutes after the import");
        Check(phone.ReadWeekCheckIns(after).ActivityDays.Any(item => item.Day == after && item.Minutes == 0.75),
            "Android activity history includes fractional minutes");
        Equal(0, phone.PreviewImport(received).ActivityChanges.Count, "Android recognizes an unchanged round trip");

        Execute(windows, "UPDATE exercises SET minutes = 38.5, calories = 300 WHERE id = 1;");
        var correction = FromWindows();
        using var corrected = WindowsBackup.FromDiaryTransfer(correction.Unlock(DiaryTransferSource.Windows, passphrase));
        var oldChoice = Choose(phone.PreviewImport(corrected).ActivityChanges, true);
        phone.SaveActivity(cycle with { Minutes = 39.5 });
        Throws<DiaryReviewRequiredException>(() => phone.Import(corrected, useTargets: false, sections: WindowsImportSections.Activities,
            activityChoices: oldChoice), "A local Android edit requires a fresh review before a Windows correction can apply");
        changes = phone.PreviewImport(corrected).ActivityChanges;
        Equal(1, phone.Import(corrected, useTargets: false, sections: WindowsImportSections.Activities,
            activityChoices: Choose(changes, false)).ActivitiesKept, "Android can keep its own edit");
        phone.Import(corrected, useTargets: false, sections: WindowsImportSections.Activities, activityChoices: Choose(changes, true));
        Equal(38.5, phone.ReadCheckInDay(day).Activities.Single(activity => activity.Name == "Cycle").Minutes,
            "An accepted correction updates the existing Android session");

        var duplicate = phone.ReadCheckInDay(day).Activities.First(activity => activity.Name == "Walk");
        phone.DeleteActivity(duplicate);
        var deletedFile = Locked(phone.ReadDiaryTransfer(day, after, includeDailyDetails: true), DiaryTransferSource.Android)
            .Unlock(DiaryTransferSource.Android, passphrase);
        var deletion = importer.PreviewTransfer(deletedFile).Activities;
        Check(deletion.Single().Incoming.Value is null, "Android publishes an explicit removal for the transferred session");
        importer.Apply(deletedFile, Ids(deletedFile), activityChoices: Choose(deletion, true));
        Equal(1L, (long)Scalar(windows, "SELECT count(*) FROM exercises WHERE name = 'Walk';"),
            "Removing a Walk keeps the other identical Walk in Windows");

        Execute(windows, """
            DELETE FROM exercises WHERE id = 2;
            INSERT INTO exercises(id,day,name,minutes,calories,energy_method)
            VALUES (2,'2026-12-13','Mobility',3.25,0,'unavailable');
            """);
        var revised = FromWindows();
        var revisedFile = revised.Unlock(DiaryTransferSource.Windows, passphrase);
        using var afterDelete = WindowsBackup.FromDiaryTransfer(revisedFile);
        changes = phone.PreviewImport(afterDelete).ActivityChanges;
        Equal(2, changes.Count, "A Windows removal and a new session stay separate when SQLite reuses a local row ID");
        phone.Import(afterDelete, useTargets: false, sections: WindowsImportSections.Activities,
            sharedFileFingerprint: revised.Fingerprint, activityChoices: Choose(changes, true));
        Equal("Mobility", phone.ReadCheckInDay(after).Activities.Single().Name, "Android removes the reviewed older activity only");
        Equal(0, phone.PreviewImport(afterDelete).ActivityChanges.Count, "A reviewed removal does not keep reappearing");

        string windowsBackup = Path.Combine(directory, "activity-windows-backup.sqlite");
        using (var snapshot = Open(windowsBackup)) windows.BackupDatabase(snapshot);
        Check(new AndroidDiaryImport(windowsBackup).ReadForExport(day, after).Activities.SequenceEqual(revisedFile.Activities),
            "A Windows backup keeps activity identifiers, recorded energy, and deletions");
        using var archive = new MemoryStream();
        phone.ExportBackup(archive, directory, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "activity-android-backup.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        Check(restored.ReadDiaryTransfer(day, after, includeDailyDetails: true).Activities.SequenceEqual(revisedFile.Activities),
            "An Android backup restores every activity and removal with its original session ID");
        Check(restored.HasReviewedSharedFile(revised.Fingerprint), "Android restores the completed activity review receipt");

        EncryptedDiaryFile.LockedDiary FromWindows() => Locked(importer.ReadForExport(day, after), DiaryTransferSource.Windows);

        EncryptedDiaryFile.LockedDiary Locked(AndroidDiaryFile file, DiaryTransferSource source) => ReadLocked(Protect(file, source, passphrase));

        static IReadOnlyDictionary<Guid, ActivityDiaryChoice> Choose(IEnumerable<ActivityDiaryChange> changes, bool useIncoming) =>
            changes.ToDictionary(change => change.Incoming.Id, change => new ActivityDiaryChoice(change, useIncoming));
    }

    private static void CheckDailyTargetExchange(string directory)
    {
        const string passphrase = "Target diary test passphrase";
        var day = new DateOnly(2026, 12, 13);
        var phone = new DiaryStore(Path.Combine(directory, "targets-android.sqlite"));
        var initialPhone = new DiaryTargets(2100, 89.75, 195.25, 75.5);
        phone.SaveTargetEdits(default, initialPhone);
        phone.Save(new MobileEntry(0, day, "Breakfast", "Test oats", 100, null, new Nutrition(180, 7, 28, 3)));

        string path = Path.Combine(directory, "targets-windows.sqlite");
        using var windows = Open(path);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        Execute(windows, """
            INSERT INTO settings VALUES ('calorie_target',1987.625),('protein_target',95.125),('fat_target',61.625),
                ('fiber_target',28),('water_target',7),('exercise_credit_percent',20);
            """);
        var importer = new AndroidDiaryImport(path);

        var windowsOutgoing = importer.ReadForExport(day, day, includeTargets: true, includeDiary: false);
        Check(windowsOutgoing.HasContents && !windowsOutgoing.HasDiaryContents, "A targets-only file does not require diary entries");
        Equal(new DiaryTransferTargets(1987.625, 95.125, null, 61.625), windowsOutgoing.Targets,
            "Windows exports exact goals, including a cleared goal");
        Check(importer.ReadForExport(day, day).Targets is null && phone.ReadDiaryTransfer(day, day).Targets is null,
            "The existing diary export path leaves targets out by default");
        foreach (var amount in new[] { 0d, -25d, double.PositiveInfinity })
            Throws<InvalidDataException>(() => Protect(windowsOutgoing with { Targets = windowsOutgoing.Targets! with { Fat = amount } },
                DiaryTransferSource.Windows, passphrase), "Invalid values cannot travel as daily goals");
        using (var json = new MemoryStream())
        {
            windowsOutgoing.Write(json);
            var file = JsonNode.Parse(json.ToArray())!.AsObject();
            var targets = file["Targets"]!.AsObject();
            Check(targets.ContainsKey("Carbs") && targets["Carbs"] is null, "A cleared target is present rather than omitted in JSON");
            targets.Remove("Carbs");
            string malformed = Path.Combine(directory, "missing-target.json");
            File.WriteAllText(malformed, file.ToJsonString());
            Throws<InvalidDataException>(() => AndroidDiaryFile.Read(malformed), "A missing target field cannot be interpreted as a clear");
        }

        var windowsFile = Locked(windowsOutgoing, DiaryTransferSource.Windows);
        using var incoming = WindowsBackup.FromDiaryTransfer(windowsFile.Unlock(DiaryTransferSource.Windows, passphrase));
        var review = phone.PreviewImport(incoming, windowsFile.Fingerprint).TargetChanges;
        Check(review.Contains(new(DiaryTargetKind.Carbs, 195.25, null)), "Android reviews the incoming clear beside the current goal");
        phone.Import(incoming, useTargets: false, sharedFileFingerprint: windowsFile.Fingerprint);
        Check(!phone.HasReviewedSharedFile(windowsFile.Fingerprint), "Skipping daily targets leaves the shared file pending");
        var editedPhone = initialPhone with { Protein = 90.5 };
        phone.SaveTargetEdits(initialPhone, editedPhone);
        Throws<DiaryReviewRequiredException>(() => phone.Import(incoming, useTargets: false, sections: WindowsImportSections.DailyTargets,
            targetChoices: Choose(review)), "An intervening Android goal edit invalidates the review");
        review = phone.PreviewImport(incoming).TargetChanges;
        var androidResult = phone.Import(incoming, useTargets: false, sections: WindowsImportSections.DailyTargets,
            sharedFileFingerprint: windowsFile.Fingerprint, targetChoices: Choose(review, DiaryTargetKind.Protein, DiaryTargetKind.Fat));
        Check(androidResult is { TargetsUpdated: 2, TargetsKept: 2 }, "Android applies the chosen goals and honors each keep choice");
        var afterPhoneReview = new DiaryTargets(1987.625, 90.5, null, 75.5);
        Equal(afterPhoneReview, phone.ReadTargets(), "Android profile goals reflect the selected changes");
        var progress = phone.ReadDailyOverview(day, day).Food;
        Check(progress.Calories is { Target: 1987.625, Remaining: 1807.625 } && progress.Carbs.Target is null && progress.Fat.Target == 75.5,
            "Android diary progress uses the imported target and the explicit clear");
        Check(phone.HasReviewedSharedFile(windowsFile.Fingerprint), "Keeping some goals still completes the exact shared review");

        phone.SaveTargetEdits(afterPhoneReview, new(2044.125, 90.5, 208.375, null));
        var settingsOnly = phone.ReadDiaryTransfer(day, day, includeDailyDetails: true, includeTargets: true, includeDiary: false);
        Check(settingsOnly.HasContents && !settingsOnly.HasDiaryContents, "Android can send targets without sending its logged breakfast");
        var mixed = phone.ReadDiaryTransfer(day, day, includeDailyDetails: true, includeTargets: true);
        Equal(1, mixed.Entries.Length, "The combined Android export includes the selected diary dates");
        Equal(settingsOnly.Targets, mixed.Targets, "Both modes use the current target settings");
        var mixedFile = Locked(mixed, DiaryTransferSource.Android);
        var received = mixedFile.Unlock(DiaryTransferSource.Android, passphrase);
        var windowsReview = importer.PreviewTransfer(received, mixedFile.Fingerprint).Targets;
        Execute(windows, "UPDATE settings SET value = 2020 WHERE key = 'calorie_target';");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(received, Ids(received), targetChoices: Choose(windowsReview)),
            "An intervening Windows edit invalidates the target choices for the mixed import");
        Equal(0L, (long)Scalar(windows, "SELECT count(*) FROM entries;"), "A stale target review cannot partially apply the diary entries");
        windowsReview = importer.PreviewTransfer(received).Targets;
        var result = importer.Apply(received, Ids(received), sharedFileFingerprint: mixedFile.Fingerprint,
            targetChoices: Choose(windowsReview, DiaryTargetKind.Protein));
        Check(result is { Added: 1, TargetsUpdated: 3, TargetsKept: 1 }, "Windows applies diary entries and selected goal edits together");
        var expectedWindows = new DiaryTransferTargets(2044.125, 95.125, 208.375, null);
        Equal(expectedWindows, DiaryTargetStorage.Read(windows), "Windows stores the new goals and removes the cleared fat goal");
        Equal(3L, (long)Scalar(windows, "SELECT count(*) FROM settings WHERE key IN ('fiber_target','water_target','exercise_credit_percent');"),
            "The four synced goals leave other settings available");
        var report = DiaryReport.Read(windows, new(day, day), "calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium");
        Equal<double?>(2044.125, report.Target(DiaryTargetTransfer.CaloriesKey), "Windows diary reports read the updated calorie goal");
        Equal<double?>(null, report.Target(DiaryTargetTransfer.FatKey), "A cleared goal disappears from Windows diary reports");
        Check(importer.HasReviewedSharedFile(mixedFile.Fingerprint), "Windows remembers the completed mixed review");
        var replay = importer.Apply(received, Ids(received), sharedFileFingerprint: mixedFile.Fingerprint);
        Check(replay is { Added: 0, TargetsUpdated: 0 } && DiaryTargetStorage.Read(windows) == expectedWindows,
            "Reopening the exact file preserves the food row and the previously kept goal");

        var returned = Locked(importer.ReadForExport(day, day, includeTargets: true, includeDiary: false), DiaryTransferSource.Windows);
        using var returnGoals = WindowsBackup.FromDiaryTransfer(returned.Unlock(DiaryTransferSource.Windows, passphrase));
        var roundTrip = phone.PreviewImport(returnGoals, returned.Fingerprint).TargetChanges;
        Equal(new TargetDiaryChange(DiaryTargetKind.Protein, 90.5, 95.125), roundTrip.Single(),
            "The returning file only proposes the remaining different goal");
        phone.Import(returnGoals, useTargets: false, sections: WindowsImportSections.DailyTargets,
            sharedFileFingerprint: returned.Fingerprint, targetChoices: Choose(roundTrip));
        Equal(0, phone.PreviewImport(returnGoals).TargetChanges.Count, "An unchanged target transfer needs no second review");

        string windowsCopy = Path.Combine(directory, "targets-windows-backup.sqlite");
        using (var copy = Open(windowsCopy)) windows.BackupDatabase(copy);
        Equal(expectedWindows, new AndroidDiaryImport(windowsCopy).ReadForExport(day, day, includeTargets: true, includeDiary: false).Targets,
            "The Windows diary snapshot retains goal changes, including a clear");
        using var archive = new MemoryStream();
        phone.ExportBackup(archive, directory, DateTimeOffset.UtcNow);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "targets-android-backup.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        Equal(expectedWindows, restored.ReadDiaryTransfer(day, day, includeTargets: true, includeDiary: false).Targets,
            "An Android backup restores the synced daily targets");
        Check(restored.HasReviewedSharedFile(returned.Fingerprint), "Restoring Android also restores the daily-target review receipt");

        restored.SaveTargetEdits(restored.ReadTargets(), default);
        var allCleared = restored.ReadDiaryTransfer(day, day, includeTargets: true, includeDiary: false);
        Check(allCleared.HasContents && allCleared.Targets == new DiaryTransferTargets(null, null, null, null),
            "A deliberate export can send all four goals as cleared");

        EncryptedDiaryFile.LockedDiary Locked(AndroidDiaryFile file, DiaryTransferSource source) => ReadLocked(Protect(file, source, passphrase));

        static IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice> Choose(IEnumerable<TargetDiaryChange> changes, params DiaryTargetKind[] keep) =>
            changes.ToDictionary(change => change.Kind, change => new TargetDiaryChoice(change, !keep.Contains(change.Kind)));
    }

    private static EncryptedDiaryFile.LockedDiary ReadLocked(byte[] contents)
    {
        using var input = new MemoryStream(contents);
        return EncryptedDiaryFile.ReadLocked(input);
    }

    private static string FingerprintFromProvider(byte[] contents)
    {
        using var input = new ProviderDiaryStream(contents);
        return EncryptedDiaryFile.ReadFingerprint(input);
    }

    private sealed class ProviderDiaryStream(byte[] contents) : MemoryStream(contents, writable: false)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 11)]);
    }

    private static byte[] Protect(AndroidDiaryFile file, DiaryTransferSource source, string passphrase)
    {
        using var output = new MemoryStream();
        EncryptedDiaryFile.Write(output, file, source, passphrase);
        return output.ToArray();
    }

    private static AndroidDiaryFile Unlock(byte[] contents, DiaryTransferSource source, string passphrase)
    {
        using var input = new MemoryStream(contents);
        return EncryptedDiaryFile.Read(input, source, passphrase);
    }

    private static HashSet<Guid> Ids(AndroidDiaryFile file) => file.Entries.Select(food => food.Id).ToHashSet();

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
