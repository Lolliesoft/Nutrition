using CalorieContext.Core;
using CalorieContext.Mobile;
using NutritionDiary.Wpf;
using MobileEntry = CalorieContext.Mobile.DiaryEntry;

internal static partial class AndroidDiaryTransferChecks
{
    private static void CheckSavedMealExchange(string directory)
    {
        const string passphrase = "Saved meal round trip phrase";
        var day = new DateOnly(2026, 12, 13);
        var phonePath = Path.Combine(directory, "saved-meal-android.sqlite");
        var windowsPath = Path.Combine(directory, "saved-meal-windows.sqlite");
        var phone = new DiaryStore(phonePath);
        var custom = new CustomFood(Guid.NewGuid().ToString("N"), "Homemade hummus", "2 tbsp", new(100, 4, 10, 5)
        {
            Details = new NutritionDetails(null, null, null, 120, null, null, null, null, null, null, 200, null)
        });
        phone.SaveCustomFood(custom, editing: false, entry: custom.ForDiary(day, "Lunch", 1.5));
        phone.Save(new MobileEntry(0, day, "Lunch", "Carrot", 45, null, new(20, 0.5, 5, 0)));
        phone.Save(new MobileEntry(0, day, "Lunch", "Mystery spice", null, null, default));
        phone.SaveMeal(day, "Lunch", "Work lunch");
        long phoneId = phone.ReadSavedMeals().Single().Id;
        using (var old = Open(phonePath))
            Execute(old, """
                DROP INDEX saved_meals_transfer;
                DROP TABLE saved_meal_transfer_reviews;
                ALTER TABLE saved_meals DROP COLUMN transfer_id;
                ALTER TABLE saved_meals DROP COLUMN transfer_revision;
                ALTER TABLE saved_meals DROP COLUMN transfer_snapshot;
                PRAGMA user_version=24;
                """);

        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(windowsPath);
        var original = PhoneExport();
        Check(original.HasContents && !original.HasDiaryContents && original.Targets is null && original.CustomFoods.Length == 0,
            "Saved meals can be sent by themselves after migrating a prior Android library");
        var sent = original.SavedMeals.Single();
        Check(sent.Meal.Foods is
            [{ Name: "Homemade hummus", Serving: "2 tbsp", Quantity: 1.5, Nutrition.Calories: 150, Nutrition.Sodium: 180 },
             { Name: "Carrot", Serving: "g", Quantity: 45 },
             { Name: "Mystery spice", Serving: null, Quantity: null, Nutrition.Calories: null }],
            "The encrypted exchange snapshots the exact food order, servings and unknown data");
        Equal(sent.Revision, PhoneExport().SavedMeals.Single().Revision, "Reading a meal again preserves its revision");
        var androidFile = ReadLocked(Protect(original, DiaryTransferSource.Android, passphrase));
        var fromAndroid = androidFile.Unlock(DiaryTransferSource.Android, passphrase);
        var add = importer.PreviewTransfer(fromAndroid, androidFile.Fingerprint).SavedMeals;
        Check(add.Single().Kind == SavedMealChangeKind.Add && !importer.HasReviewedSharedFile(androidFile.Fingerprint),
            "Windows previews a new meal before recording the file as reviewed");
        Equal(1, importer.Apply(fromAndroid, new HashSet<Guid>(), sharedFileFingerprint: androidFile.Fingerprint,
            savedMealChoices: Choices(add)).SavedMeals.Added, "Windows adds the selected Saved Meal");
        long windowsId = (long)Scalar(windows, "SELECT id FROM saved_meals;");
        var items = WindowsSavedMealStorage.ReadItems(windows, null, windowsId);
        Check(items is
            [{ Serving: "2 tbsp", Quantity: 1.5, Nutrition.Sodium: 180, Nutrition.Potassium: 300 },
             { Serving: "g", Quantity: 45 },
             { Serving: "Logged portion", Nutrition.Calories: null }],
            "The Windows library stores the portions and nutrient snapshot");
        Equal(0L, (long)Scalar(windows, "SELECT COUNT(*) FROM entries;"), "Reviewing a template does not log a Windows meal");
        Equal(0, importer.PreviewTransfer(fromAndroid).SavedMeals.Length, "The same revision stays reviewed outside its original file");

        Execute(windows, """
            UPDATE saved_meals SET name='Renamed lunch';
            UPDATE saved_meal_items SET oxalate=7.5 WHERE name='Carrot';
            """);
        var updated = WindowsExport().SavedMeals.Single();
        Check(updated.Id == sent.Id && updated.Revision != sent.Revision && updated.Meal.Foods[1].Oxalate == 7.5,
            "Windows preserves the meal identity while exporting edits");
        var windowsFile = ReadLocked(Protect(WindowsExport(), DiaryTransferSource.Windows, passphrase));
        using var fromWindows = WindowsBackup.FromDiaryTransfer(windowsFile.Unlock(DiaryTransferSource.Windows, passphrase));
        var update = phone.PreviewImport(fromWindows, windowsFile.Fingerprint).SavedMealChanges;
        Check(update.Single() is { Kind: SavedMealChangeKind.Update, Local.Name: "Work lunch", DestinationName: "Renamed lunch" },
            "Android compares the saved and renamed templates under the same ID");
        var comparison = new SavedMealReviewItem(update.Single(), "Android", "Windows", useIncoming: false).Comparison;
        Check(comparison.Any(row => row is { Label: "Oxalate", Local: "—" } &&
            row.Incoming == $"{7.5:G} mg"),
            "Review shows a changed nutrient even when the food name, portion and calories are identical");
        Equal(1, phone.Import(fromWindows, useTargets: false, sections: WindowsImportSections.SavedMeals,
            sharedFileFingerprint: windowsFile.Fingerprint, savedMealChoices: Choices(update)).SavedMeals.Updated,
            "Android applies the selected rename and food edit");
        Check(phone.ReadSavedMeals().Single() is { Name: "Renamed lunch", Id: var id } && id == phoneId,
            "Android keeps one local meal with the same local row ID");
        var logDate = day.AddDays(1);
        phone.AddSavedMeal(phoneId, logDate, "Dinner");
        Check(phone.ReadDay(logDate) is
            [{ Serving: "2 tbsp", Quantity: 1.5, Nutrition.Details.Sodium: 180, Nutrition.Details.CustomFoodId: var foodId },
             { Grams: 45, Serving: null, Nutrition.Details.Oxalate: 7.5 },
             { Grams: null, Quantity: null, Nutrition.Calories: null }] && foodId == custom.Id,
            "Logging uses the original portions and nutrition and keeps the custom food reference on Android");
        Equal(0, importer.PreviewTransfer(PhoneExport()).SavedMeals.Length, "Windows sees the accepted return revision as already in its library");

        phone.SaveMeal(day, "Lunch", "Second lunch");
        Execute(windows, "UPDATE saved_meals SET name='second lunch';");
        using var collision = WindowsBackup.FromDiaryTransfer(WindowsExport());
        var stale = phone.PreviewImport(collision).SavedMealChanges;
        Equal("second lunch (2)", stale.Single().DestinationName, "A rename collision has an explicit numbered destination");
        phone.SaveMeal(day, "Lunch", "Second lunch (2)");
        Throws<DiaryReviewRequiredException>(() => phone.Import(collision, useTargets: false, sections: WindowsImportSections.SavedMeals,
            savedMealChoices: Choices(stale)), "A newly occupied name requires a fresh review");
        var refreshed = phone.PreviewImport(collision).SavedMealChanges;
        Equal("second lunch (3)", refreshed.Single().DestinationName, "Review finds the next available name");
        Equal(1, phone.Import(collision, useTargets: false, sections: WindowsImportSections.SavedMeals,
            savedMealChoices: Choices(refreshed, useIncoming: false)).SavedMeals.Kept, "The existing Android meal can be kept");

        using var backupFile = new MemoryStream();
        phone.ExportBackup(backupFile, directory, DateTimeOffset.UtcNow);
        backupFile.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(backupFile, directory);
        var restored = new DiaryStore(Path.Combine(directory, "saved-meal-android-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        var restoredMeal = restored.ReadDiaryTransfer(day, day, includeDiary: false, includeSavedMeals: true)
            .SavedMeals.Single(meal => meal.Id == sent.Id);
        Check(restoredMeal.Revision == updated.Revision && restored.HasReviewedSharedFile(windowsFile.Fingerprint) &&
            restored.PreviewImport(collision).SavedMealChanges.Count == 0,
            "Android backup keeps the meal identity, the accepted version and the declined rename");

        using (var copy = Open(Path.Combine(directory, "saved-meal-windows-restored.sqlite")))
        {
            windows.BackupDatabase(copy);
            var recovered = new AndroidDiaryImport(copy.DataSource);
            Check(recovered.HasReviewedSharedFile(androidFile.Fingerprint) && recovered.PreviewTransfer(fromAndroid).SavedMeals.Length == 0,
                "Windows backup retains the Saved Meal review history");
        }

        AndroidDiaryFile PhoneExport() => phone.ReadDiaryTransfer(day, day, includeDiary: false, includeSavedMeals: true);
        AndroidDiaryFile WindowsExport() => importer.ReadForExport(day, day, includeDiary: false, includeSavedMeals: true);
        static IReadOnlyDictionary<Guid, SavedMealChoice> Choices(IEnumerable<SavedMealChange> changes, bool useIncoming = true) =>
            changes.ToDictionary(change => change.Incoming.Id, change => new SavedMealChoice(change, useIncoming));
    }
}
