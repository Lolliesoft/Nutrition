using System.Text.Json.Nodes;
using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

internal static partial class AndroidDiaryTransferChecks
{
    internal static void RunCompatibility()
    {
        var folder = Directory.CreateTempSubdirectory("cc-compatibility-");
        try
        {
            CheckDiaryFormats(folder.FullName);
            CheckMixedDayExchange(folder.FullName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckDiaryFormats(string folder)
    {
        // Keep one wire sample independent of the current writer. Version 1
        // omits unknown amounts and has none of the optional transfer sections.
        string path = Path.Combine(folder, "transfer.json");
        File.WriteAllText(path, """
            {"Kind":"CalorieContext.AndroidDiary","Version":1,"Start":"2024-02-29","End":"2024-02-29",
             "Entries":[{"Id":"3a84969a-a47b-4f39-842d-e76fd42755f1","Day":"2024-02-29","Meal":"Lunch",
              "Name":"Café latte","Serving":"1 cup","Quantity":1.5,
              "Nutrition":{"Calories":175.25,"Fat":0,"Additional":{"Iron":0.125}}}]}
            """);
        var old = AndroidDiaryFile.Read(path);
        var item = old.Entries.Single();
        Check(item is { Name: "Café latte", Quantity: 1.5, Nutrition: { Calories: 175.25, Protein: null, Fat: 0, Additional.Iron: 0.125 } },
            "Legacy portions preserve Unicode, missing amounts and reported zeroes.");
        var day = new DateOnly(2024, 2, 29);
        var empty = new AndroidDiaryFile(day, day, []);
        var portion = new SavedMealTransferFood(item.Name, item.Serving, item.Quantity, item.Nutrition);
        var extended = item.Nutrition with { Additional = item.Nutrition.Additional with { VitaminC = 0 } };
        // Old readers must get the earliest format that can represent the entire selection.
        (int Version, AndroidDiaryFile Payload)[] cases =
        [
            (1, old),
            (2, empty with { Water = [new(day, 1250)] }),
            (3, empty with { Notes = [new(day, "Lunch\n☕")] }),
            (4, empty with { Weights = [new(day, null)] }),
            (5, empty with { Activities = [new(Guid.NewGuid(), day, null)] }),
            (6, empty with { Targets = new(null, 100, null, 75) }),
            (7, empty with { CustomFoods = [new(item.Id, Guid.NewGuid(), new(item.Name, item.Serving, item.Nutrition))] }),
            (8, empty with { SavedMeals = [new(item.Id, Guid.NewGuid(), new("Coffee", "Lunch", [portion]))] }),
            (9, empty with { MealDrafts = [new(Guid.NewGuid(), new(day, []))] }),
            (10, empty with { Calendar = [new(day, false, null, new(new(1950, null, null, null), 2000))] }),
            (11, old with { Entries = [item with { Nutrition = extended }] }),
            (11, empty with { MealDrafts = [new(Guid.NewGuid(), new(day, [new("Lunch", portion with { Nutrition = extended })]))] }),
            (12, empty with { Reports = ReportPreferences.Empty.WithGoal(4, "900", true) })
        ];

        foreach (var (version, payload) in cases)
        {
            using (var stream = File.Create(path)) payload.Write(stream);
            var json = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
            Equal(version, json["Version"]!.GetValue<int>(), $"Expected transfer format {version}");
            using var roundTrip = new MemoryStream();
            AndroidDiaryFile.Read(path).Write(roundTrip);
            Check(JsonNode.DeepEquals(json, JsonNode.Parse(roundTrip.ToArray())), $"Transfer format {version} lost data.");
            json["Version"] = version == 1 ? 13 : 1;
            File.WriteAllText(path, json.ToJsonString());
            Throws<InvalidDataException>(() => AndroidDiaryFile.Read(path),
                $"Refuse an unknown or understated version for format {version} before preview.");
        }
        Console.WriteLine("Android–Windows exchange formats 1–12 passed for legacy input, minimum versions, round trips and mismatched versions.");
    }

    private static void CheckMixedDayExchange(string folder)
    {
        const string phrase = "Sample mixed-day exchange";
        var day = new DateOnly(2026, 12, 22);
        string mobile = Path.Combine(folder, "phone.db");
        var phone = new DiaryStore(mobile) { PlanDay = () => day };
        var measurements = new ServingMeasurements(100, 4);
        var food = new CustomFood(Guid.NewGuid().ToString("N"), "Lentil soup", "1 cup", new(160, 8, 24, 4)
        {
            Details = new NutritionDetails { ServingMeasurements = measurements, Oxalate = 6, VitaminC = 5, VitaminB12 = 0 }
        });
        phone.SaveCustomFood(food, editing: false, entry: food.ForDiary(day, "Breakfast", 1));
        phone.Save(food.ForDiary(day, "Lunch", 150, PortionUnit.Grams));
        phone.Save(food.ForDiary(day, "Dinner", 1));
        phone.SaveActivity(new(0, day, "Walking", 25) { Energy = new(100, "manual-active") });
        phone.SaveTargetEdits(default, new(2000, 120, 200, 75));
        phone.SaveActivityGoals(new(Allowance: new(25, 100) { UseSavedWorkouts = true }));
        phone.SaveDiaryNote(day, "Breakfast\nLunch");
        phone.SaveWater(new(0, day, 925, 600));
        phone.SaveWeight(new(day, 169.25, WeightUnit.Pounds));
        AndroidDiaryFile Export() => phone.ReadDiaryTransfer(day, day, includeDailyDetails: true, includeTargets: true);
        var sent = ReadLocked(Protect(Export(), DiaryTransferSource.Android, phrase));
        var incoming = sent.Unlock(DiaryTransferSource.Android, phrase);
        Check(incoming.Targets?.Calories == 2000 && incoming.Activities.Single().Value?.Energy?.Calories == 100,
            "Transfer the base target and exercise separately without crediting the target in transit.");

        string path = Path.Combine(folder, "windows.db");
        using var windows = Open(path);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var desktop = new AndroidDiaryImport(path);
        var preview = desktop.PreviewTransfer(incoming, sent.Fingerprint);
        AndroidDiaryImportResult ApplyOnWindows() => desktop.Apply(incoming, Ids(incoming), sharedFileFingerprint: sent.Fingerprint,
            includeWater: true, waterChoices: preview.Water.ToDictionary(c => c.Day, c => new WaterDiaryChoice(c, true)),
            includeNotes: true, noteChoices: preview.Notes.ToDictionary(c => c.Day, c => new DiaryNoteChoice(c, true)),
            weightChoices: preview.Weights.ToDictionary(c => c.Day, c => new WeightDiaryChoice(c, true)),
            activityChoices: preview.Activities.ToDictionary(c => c.Incoming.Id, c => new ActivityDiaryChoice(c, true)),
            targetChoices: preview.Targets.ToDictionary(c => c.Kind, c => new TargetDiaryChoice(c, true)));

        // Fail late in the transaction, after foods and activities have been written.
        Execute(windows, """
            CREATE TRIGGER fail_target BEFORE INSERT ON settings WHEN NEW.key='fat_target'
            BEGIN SELECT RAISE(ABORT, 'Test target failure'); END;
            """);
        Throws<SqliteException>(() => ApplyOnWindows(), "Windows should abort the mixed day.");
        Check(!desktop.ReadForExport(day, day).HasContents && DiaryTargetStorage.Read(windows) == new DiaryTransferTargets(null, null, null, null)
            && !desktop.HasReviewedSharedFile(sent.Fingerprint), "Windows failure left a partial day, goal or receipt.");
        Execute(windows, "DROP TRIGGER fail_target;");
        Check(ApplyOnWindows() is { Added: 3, NotesUpdated: 1, WeightsUpdated: 1, ActivitiesUpdated: 1, WaterUpdated: 1, TargetsUpdated: 4 }
            && desktop.HasReviewedSharedFile(sent.Fingerprint), "Windows retry applies every reviewed section together.");
        var unedited = desktop.ReadForExport(day, day, includeTargets: true);
        Check(unedited.Entries.SequenceEqual(incoming.Entries) && unedited.Activities.SequenceEqual(incoming.Activities)
            && unedited.Water.SequenceEqual(incoming.Water) && unedited.Notes.SequenceEqual(incoming.Notes)
            && unedited.Weights.SequenceEqual(incoming.Weights) && unedited.Targets == incoming.Targets,
            "Windows preserves IDs, units, extended nutrients, notes and targets on return.");

        using (var tx = windows.BeginTransaction())
        {
            using var command = windows.CreateCommand();
            command.Transaction = tx;
            command.CommandText = $"SELECT {DiaryEntryStorage.EntryFields} FROM entries;";
            var rows = new List<NutritionDiary.Wpf.DiaryEntry>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) rows.Add(DiaryEntryStorage.ReadEntry(reader));
            foreach (var row in rows)
                DiaryEntryStorage.UpdateDiaryEntry(tx, row.Meal switch
                {
                    "Breakfast" => row with { Meal = "Morning snack" },
                    "Lunch" => row with { Quantity = 300, Nutrition = row.Nutrition.Scale(2) },
                    _ => row with { Serving = "1 bowl" }
                });
            tx.Commit();
        }
        Execute(windows, "UPDATE exercises SET calories=180; UPDATE settings SET value=2050 WHERE key='calorie_target';");
        var returned = ReadLocked(Protect(desktop.ReadForExport(day, day, includeTargets: true), DiaryTransferSource.Windows, phrase));
        using var changes = WindowsBackup.FromDiaryTransfer(returned.Unlock(DiaryTransferSource.Windows, phrase));
        var review = phone.PreviewImport(changes, returned.Fingerprint);
        ImportResult ApplyOnPhone() => phone.Import(changes, useTargets: false,
            sections: WindowsImportSections.Diary | WindowsImportSections.Activities | WindowsImportSections.DailyTargets,
            choices: review.DiaryChanges.ToDictionary(c => c.TransferId, c => new WindowsDiaryChoice(c, true)),
            sharedFileFingerprint: returned.Fingerprint,
            activityChoices: review.ActivityChanges.ToDictionary(c => c.Incoming.Id, c => new ActivityDiaryChoice(c, true)),
            targetChoices: review.TargetChanges.ToDictionary(c => c.Kind, c => new TargetDiaryChoice(c, true)));

        using (var db = Open(mobile))
            Execute(db, """
                CREATE TRIGGER fail_target BEFORE UPDATE ON settings WHEN NEW.key='calorie_target'
                BEGIN SELECT RAISE(ABORT, 'Test target failure'); END;
                """);
        Throws<SqliteException>(() => ApplyOnPhone(), "Android should abort the mixed day.");
        var unchanged = Export();
        Check(unchanged.Entries.SequenceEqual(incoming.Entries) && unchanged.Activities.SequenceEqual(incoming.Activities)
            && unchanged.Targets == incoming.Targets && !phone.HasReviewedSharedFile(returned.Fingerprint),
            "Android failure left a partial food, exercise, goal or receipt.");
        using (var db = Open(mobile)) Execute(db, "DROP TRIGGER fail_target;");
        Check(ApplyOnPhone() is { AddedEntries: 0, UpdatedEntries: 3, ActivitiesUpdated: 1, TargetsUpdated: 1 }
            && phone.HasReviewedSharedFile(returned.Fingerprint), "The retry updates the original records exactly once.");
        var meals = phone.ReadDay(day).ToDictionary(entry => entry.Meal);
        Check(meals["Morning snack"].Nutrition.Details is { ServingMeasurements: var serving, Oxalate: 6 } && serving == measurements,
            "Changing the meal preserves the original package measurements and local oxalate.");
        Check(meals["Lunch"] is { Grams: 300, Serving: "1 cup", Nutrition.Details: { Oxalate: 18, VitaminC: 15, VitaminB12: 0 } }
            && meals["Lunch"].Nutrition.Details.ServingMeasurements == measurements,
            "A gram edit scales portion-bound amounts and keeps per-serving measurements.");
        Check(meals["Dinner"].Nutrition.Details is { ServingMeasurements: null, Oxalate: null },
            "A different serving unit discards incompatible local measurements.");
        var summary = phone.ReadDailyOverview(day, day);
        Check(summary.Food.Calories.Target == 2050 && summary.Activity!.Balance(summary.Food.Calories, day, null)
            is { Active: 180, Credit: 100, Net: 620 }, "Credit the corrected workout once under the local cap.");
        Check(phone.PreviewImport(changes) is { AlreadyImported: 3, DiaryChanges.Count: 0, ActivityChanges.Count: 0, TargetChanges.Count: 0 }
            && desktop.PreviewTransfer(Export()).Foods.All(row => row.Disposition == AndroidDiaryDisposition.AlreadyInWindows),
            "An unchanged exchange after retry has no additional changes.");
        Console.WriteLine("Android–Windows mixed diary round trip passed for interrupted writes, retries, serving metadata and local calorie limits.");
    }
}
