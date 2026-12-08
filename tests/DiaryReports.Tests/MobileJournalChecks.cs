using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileJournalChecks
{
    internal const string RemoveJournalTables = MobileHealthRecordChecks.RemoveHealthRecordTables +
        "DROP TABLE health_events; DROP TABLE day_notes; DROP TABLE medication_log; DROP TABLE saved_medications;";
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly DateOnly Earlier = Today.AddDays(-1);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-journal-");
        try
        {
            var path = Path.Combine(folder.FullName, "diary.sqlite");
            var prior = new DiaryStore(path);
            prior.Save(Food(Today, "Breakfast", "Previous food", new(100, 4, 12, 3)
            {
                Details = default(NutritionDetails) with { Sodium = 110, SaturatedFat = 0, Potassium = 65 }
            }));
            RunSql(path, RemoveJournalTables + "PRAGMA user_version = 10;");

            using var legacy = new MemoryStream();
            using (var snapshot = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                CalorieContext.Core.DiaryBackupArchive.WriteAndroid(snapshot, legacy, DateTimeOffset.UnixEpoch);
            legacy.Position = 0;
            using var previous = DiaryStore.PrepareAndroidBackup(legacy, folder.FullName);
            var diary = new DiaryStore(path);
            var upgraded = diary.ReadDailyOverview(Today, Today);
            Require(previous.SchemaVersion == 10 && previous.Summary.DiaryNotes == 0 && previous.Summary.MedicationLogs == 0
                && upgraded.Note is null && upgraded.Medications.Count == 0 && upgraded.Food.Calories.Logged.Subtotal == 100,
                "Version ten gets the new storage without losing diary entries and remains restorable.");
            CheckTotals(diary);
            CheckJournal(diary, folder.FullName);

            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored-old.sqlite"));
            restored.RestoreAndroidBackup(previous, folder.FullName, saveRecovery: null);
            Require(restored.ReadDay(Today).Single().Name == "Previous food" && restored.ReadSavedMedications().Count == 0,
                "An older Android backup restores with empty journal tables.");
            Console.WriteLine("Android diary customization passed for nutrient order, meal coverage, manual entries, notes, medication logs, and backup restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckTotals(DiaryStore diary)
    {
        Require(diary.ReadDiaryNutrients().Select(nutrient => nutrient.Name).SequenceEqual(["Sodium", "Saturated fat", "Cholesterol"]),
            "The migrated diary starts with the three default extras.");
        var manual = Food(Today, "Breakfast", "Manual food", new(140, 6, null, 0)
        {
            Details = default(NutritionDetails) with { SaturatedFat = 0 }
        });
        diary.Save(manual);
        diary.Save(Food(Today, "Dinner", "Dinner", new(120, 5, 20, 3)
        {
            Details = default(NutritionDetails) with { Sodium = 40, Potassium = 55 }
        }));
        var custom = new CustomFood(Guid.NewGuid().ToString("N"), "Previous custom food", "1 slice", new Nutrition(0, null, null, null));
        diary.SaveCustomFood(custom, editing: false, entry: custom.ForDiary(Earlier, "Lunch", 1));
        diary.Save(Food(Today.AddDays(1), "Lunch", "Future manual food", new(0, null, null, null)));
        var potassium = DiaryNutrient.Optional.Single(nutrient => nutrient.Name == "Potassium");
        var sodium = DiaryNutrient.Optional.Single(nutrient => nutrient.Name == "Sodium");
        var satFat = DiaryNutrient.Optional.Single(nutrient => nutrient.Name == "Saturated fat");
        diary.SaveDiaryNutrients([potassium, satFat, sodium]);

        var summary = diary.ReadDailyOverview(Today, Today);
        var breakfast = summary.Food.Meals.Single(meal => meal.Name == "Breakfast");
        Require(summary.Streak == new DiaryStreak(2, 2) && diary.ReadDailyOverview(Today.AddDays(1), Today).Streak == summary.Streak,
            "Manual and saved custom portions count by date. The badge also appears while viewing a future date.");
        Require(breakfast.Energy == "240 kcal" && breakfast.Macros[0].Logged == new LoggedNutrient(10, 2, 2)
            && breakfast.Macros[1].Logged == new LoggedNutrient(12, 1, 2) && breakfast.Macros[2].Logged == new LoggedNutrient(3, 2, 2),
            "Meal recaps use that meal's own calories, protein, carbs and fat, including a known partial total.");
        Require(summary.Food.ExtraNutrients.Select(total => total.Nutrient).SequenceEqual([potassium, satFat, sodium])
            && breakfast.ExtraNutrients.Select(total => total.Nutrient).SequenceEqual([potassium, satFat, sodium])
            && summary.Food.ExtraNutrients[0].Logged == new LoggedNutrient(120, 2, 3)
            && breakfast.ExtraNutrients[0].Logged == new LoggedNutrient(65, 1, 2)
            && breakfast.ExtraNutrients[1].Logged == new LoggedNutrient(0, 2, 2)
            && summary.Food.Meals.Single(meal => meal.Name == "Snacks").Macros.Count == 0,
            "One saved choice drives both summaries, and measured zeros remain distinct from missing values and empty meals.");
        diary.SaveDiaryNutrients([]);
        Require(diary.ReadDailyOverview(Today, Today).Food.ExtraNutrients.Count == 0,
            "An explicit empty selection keeps the extra row hidden.");
        diary.SaveDiaryNutrients([potassium, sodium]);
    }

    private static void CheckJournal(DiaryStore diary, string workspace)
    {
        var date = Today.AddDays(3);
        const string note = "Try a different lunch.\nI should have eaten more protein.";
        diary.SaveDiaryNote(date, note);
        diary.SaveDiaryNote(Earlier, "Delete this note");
        diary.SaveDiaryNote(Earlier, "  \n ");
        var item = new SavedMedication(Guid.NewGuid(), "Sample supplement", "1 tablet");
        diary.SaveMedication(item, editing: false);
        var first = Guid.NewGuid();
        Parallel.Invoke(() => diary.LogMedication(date, item.Id, first, time: null),
            () => diary.LogMedication(date, item.Id, first, time: null));
        var current = diary.ReadDailyOverview(date, Today);
        var firstLog = current.Medications.Single();
        Require(current.Note == note && diary.ReadDailyOverview(Earlier, Today).Note is null
            && firstLog is { Amount: "1 tablet", TimeTaken: null } && current.Streak == new DiaryStreak(2, 2)
            && !current.Food.Meals.Any(meal => meal.HasEntries),
            "Notes are date-scoped and medication retries create one log without creating food or extending the streak.");

        diary.SaveMedication(item with { Amount = "2 tablets" }, editing: true);
        diary.LogMedication(date, item.Id, Guid.NewGuid(), new TimeOnly(18, 5));
        Require(diary.ReadDailyOverview(date, Today).Medications.Select(log => log.Amount).SequenceEqual(["1 tablet", "2 tablets"]),
            "Changing a saved item applies to new logs and keeps the earlier amount.");
        diary.SaveMedicationLog(firstLog with { Amount = "half tablet", TimeTaken = new TimeOnly(8, 10) });
        diary.DeleteMedication(item.Id);
        var reusable = new SavedMedication(Guid.NewGuid(), "Another saved item", null);
        diary.SaveMedication(reusable, editing: false);
        var logs = diary.ReadDailyOverview(date, Today).Medications;
        Require(logs[0].Amount == "half tablet" && logs[0].TimeTaken == new TimeOnly(8, 10)
            && logs[1].Amount == "2 tablets" && diary.ReadSavedMedications().SequenceEqual([reusable]),
            "Editing one dated log and removing a saved item preserves the other recorded dose.");

        using var archive = new MemoryStream();
        diary.ExportBackup(archive, workspace, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, workspace);
        Require(backup.Summary is { DiaryNotes: 1, SavedMedications: 1, MedicationLogs: 2 }
            && backup.Summary.LatestDiaryDay == date, "Backup preview includes journal counts and the most recent diary date.");
        var restored = new DiaryStore(Path.Combine(workspace, "restored-current.sqlite"));
        restored.RestoreAndroidBackup(backup, workspace, saveRecovery: null);
        var restoredDay = restored.ReadDailyOverview(date, Today);
        Require(restoredDay.Note == note && restoredDay.Medications.SequenceEqual(logs)
            && restored.ReadSavedMedications().SequenceEqual([reusable])
            && restored.ReadDiaryNutrients().SequenceEqual(diary.ReadDiaryNutrients()),
            "Android backup restores text, independently recorded doses, library and nutrient order.");
        restored.DeleteMedicationLog(logs[0]);
        Require(restored.ReadDailyOverview(date, Today).Medications.SequenceEqual([logs[1]]),
            "Removing a dated log leaves the other dose and its date intact.");
    }

    private static DiaryEntry Food(DateOnly day, string meal, string name, Nutrition nutrition) =>
        new(0, day, meal, name, null, null, nutrition);

    private static void RunSql(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
