using CalorieContext.Core;
using CalorieContext.Mobile;
using NutritionDiary.Wpf;

internal static partial class AndroidDiaryTransferChecks
{
    private static void CheckCustomFoodExchange(string directory)
    {
        const string passphrase = "Custom food round trip phrase";
        var day = new DateOnly(2026, 12, 13);
        string phonePath = Path.Combine(directory, "custom-food-android.sqlite");
        string windowsPath = Path.Combine(directory, "custom-food-windows.sqlite");
        var phone = new DiaryStore(phonePath);
        var food = new CustomFood(Guid.NewGuid().ToString("N"), "Homemade soup", "100 g", new(140, 7, 22, 3)
        {
            Details = new NutritionDetails(null, null, null, 125, 4, null, null, null, null, null, 210, null, 18)
            {
                ServingMeasurements = new(100, 2)
            }
        });
        phone.SaveCustomFood(food, editing: false, entry: food.ForDiary(day, "Dinner", 1));
        phone.SetFoodFavorite(FoodFavorite.ForCustom(food.Id), true);
        using (var old = Open(phonePath))
            Execute(old, """
                DROP INDEX custom_foods_transfer;
                DROP TABLE custom_food_transfer_reviews;
                ALTER TABLE custom_foods DROP COLUMN transfer_id;
                ALTER TABLE custom_foods DROP COLUMN transfer_revision;
                ALTER TABLE custom_foods DROP COLUMN transfer_snapshot;
                PRAGMA user_version=23;
                """);

        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        Execute(windows, "CREATE TABLE recent_foods(food_id INTEGER, kind TEXT, name TEXT);");
        AndroidDiaryImport.CreateTable(windows);
        var importer = new AndroidDiaryImport(windowsPath);

        var original = PhoneExport();
        Check(!original.HasDiaryContents && original.Targets is null && original.HasContents,
            "A custom-food-only export has library data even without diary entries or targets");
        var first = original.CustomFoods.Single();
        Equal(first, PhoneExport().CustomFoods.Single(), "An unchanged Android food retains its identity and revision");
        var androidFile = ReadLocked(Protect(original, DiaryTransferSource.Android, passphrase));
        var fromAndroid = androidFile.Unlock(DiaryTransferSource.Android, passphrase);
        Equal(CustomFoodChangeKind.Add, importer.PreviewTransfer(fromAndroid, androidFile.Fingerprint).CustomFoods.Single().Kind,
            "Windows previews the incoming library record as a new food");
        Check(!importer.HasReviewedSharedFile(androidFile.Fingerprint), "Preview leaves the custom food transfer pending");
        Equal(1, importer.Apply(fromAndroid, new HashSet<Guid>(), sharedFileFingerprint: androidFile.Fingerprint,
            customFoodChoices: Choices(importer.PreviewTransfer(fromAndroid).CustomFoods)).CustomFoods.Added,
            "The selected food is saved in the Windows library");
        Check(importer.HasReviewedSharedFile(androidFile.Fingerprint), "Applying the food confirms the shared inbox receipt");
        Equal(0, importer.PreviewTransfer(RoundTrip(original, DiaryTransferSource.Android)).CustomFoods.Length,
            "A separately encrypted repeat still recognizes the food revision");
        Equal(0L, (long)Scalar(windows, "SELECT count(*) FROM entries;"), "The library import does not log a Windows meal");

        long localId = (long)Scalar(windows, "SELECT id FROM custom_foods WHERE name='Homemade soup';");
        Execute(windows, "UPDATE custom_foods SET sodium=200 WHERE name='Homemade soup';");
        using (var sameServing = WindowsBackup.FromDiaryTransfer(WindowsExport()))
        {
            var choices = Choices(phone.PreviewImport(sameServing).CustomFoodChanges);
            Equal(1, phone.Import(sameServing, useTargets: false, sections: WindowsImportSections.CustomFoods,
                customFoodChoices: choices).CustomFoods.Updated, "Android accepts the revised nutrients for the same serving");
            Equal(food.PerServing.Details.ServingMeasurements,
                phone.ReadCustomFoods().Single().PerServing.Details.ServingMeasurements,
                "Updating nutrients for the same serving keeps Android's reviewed measurements");
        }
        Execute(windows, """
            UPDATE custom_foods SET unit='75 g', sodium=265.5 WHERE name='Homemade soup';
            INSERT INTO custom_foods(name,unit,calories,sodium) VALUES('Unknown calories', '1 bowl', NULL, 30);
            """);
        var changed = WindowsExport();
        var edited = changed.CustomFoods.Single(item => item.Id == first.Id);
        Check(edited.Revision != first.Revision && edited.Food is { Serving: "75 g", Nutrition.Sodium: 265.5 },
            "Windows keeps the stable ID and exports a new revision with the edited portion and sodium");
        Equal<double?>(18, edited.Food.Nutrition.Additional.Magnesium, "Windows sends back the imported micronutrients");
        var windowsFile = ReadLocked(Protect(changed, DiaryTransferSource.Windows, passphrase));
        using var fromWindows = WindowsBackup.FromDiaryTransfer(windowsFile.Unlock(DiaryTransferSource.Windows, passphrase));
        var preview = phone.PreviewImport(fromWindows, windowsFile.Fingerprint).CustomFoodChanges;
        Check(preview.Single(change => change.Incoming.Id == first.Id) is
            { Kind: CustomFoodChangeKind.Update, Local.Serving: "100 g", Local.Nutrition.Sodium: 200 },
            "Android compares the current and incoming serving and sodium under the same identity");
        var result = phone.Import(fromWindows, useTargets: false, sections: WindowsImportSections.CustomFoods,
            sharedFileFingerprint: windowsFile.Fingerprint, customFoodChoices: Choices(preview));
        Check(result.CustomFoods is { Added: 1, Updated: 1 }, "Android applies the accepted library changes");
        var updated = phone.ReadCustomFoods().Single(item => item.Id == food.Id);
        Check(updated.Serving == "75 g" && updated.PerServing.Details.Sodium == 265.5 && phone.ReadFoodFavorites().Contains(FoodFavorite.ForCustom(food.Id)),
            "The updated Android food keeps its identity, favorite, and exact sodium amount");
        Check(updated.PerServing.Details.ServingMeasurements is null &&
            phone.ReadDay(day).Single().Nutrition.Details.ServingMeasurements == food.PerServing.Details.ServingMeasurements,
            "A new serving drops the old conversion in the library and keeps it on the logged portion");
        var logged = updated.ForDiary(day, "Lunch", 2);
        Check(logged is { Serving: "75 g", Quantity: 2, Nutrition.Details.Sodium: 531 } &&
            phone.ReadDay(day).Single().Nutrition.Details.Sodium == 125,
            "New portions scale the updated sodium and the earlier entry retains its own snapshot");
        Equal<double?>(null, phone.ReadCustomFoods().Single(item => item.Name == "Unknown calories").ForDiary(day, "Lunch", 1).Nutrition.Calories,
            "Android keeps missing energy distinct from zero when logging a synced food");
        Equal(localId, (long)Scalar(windows, "SELECT id FROM custom_foods WHERE name='Homemade soup';"), "Windows retains its own local ID");

        Execute(windows, "UPDATE custom_foods SET unit='100 g', sodium=125 WHERE name='Homemade soup';");
        using var reverted = WindowsBackup.FromDiaryTransfer(WindowsExport());
        var stale = phone.PreviewImport(reverted).CustomFoodChanges;
        Check(stale.Single().Incoming.Revision != first.Revision, "A deliberate return to old values is a new revision");
        phone.SaveCustomFood(updated with { Name = "Phone soup" }, editing: true);
        Throws<DiaryReviewRequiredException>(() => phone.Import(reverted, useTargets: false, sections: WindowsImportSections.CustomFoods,
            customFoodChoices: Choices(stale)), "An intervening edit invalidates the selected review");
        var current = phone.PreviewImport(reverted).CustomFoodChanges;
        Equal(1, phone.Import(reverted, useTargets: false, sections: WindowsImportSections.CustomFoods,
            customFoodChoices: Choices(current, useIncoming: false)).CustomFoods.Kept, "Keeping Android completes this version review");
        Equal(0, phone.PreviewImport(reverted).CustomFoodChanges.Count, "Keeping the local version remembers the incoming revision");

        var localMatch = new CustomFood(Guid.NewGuid().ToString("N"), "Exact legacy match", "1 plate", new(100, null, null, null));
        phone.SaveCustomFood(localMatch, editing: false);
        Execute(windows, "INSERT INTO custom_foods(name,unit,calories) VALUES('Exact legacy match','1 plate',100);");
        using var link = WindowsBackup.FromDiaryTransfer(WindowsExport());
        var linkChanges = phone.PreviewImport(link).CustomFoodChanges;
        Equal(CustomFoodChangeKind.Link, linkChanges.Single().Kind, "A unique exact match can be linked before its first export");
        Equal(1, phone.Import(link, useTargets: false, sections: WindowsImportSections.CustomFoods,
            customFoodChoices: Choices(linkChanges)).CustomFoods.Linked, "Linking uses the existing Android food row");
        Equal(localMatch.Id, phone.ReadCustomFoods().Single(item => item.Name == "Exact legacy match").Id,
            "An exact match preserves the Android library ID");

        using var backupFile = new MemoryStream();
        phone.ExportBackup(backupFile, directory, DateTimeOffset.UtcNow);
        backupFile.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(backupFile, directory);
        var restored = new DiaryStore(Path.Combine(directory, "custom-food-android-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        Check(restored.HasReviewedSharedFile(windowsFile.Fingerprint) && restored.PreviewImport(reverted).CustomFoodChanges.Count == 0,
            "An Android backup restores both file receipts and custom food revisions");
        Check(restored.ReadCustomFoods().Any(item => item.Name == "Unknown calories" && item.PerServing.Calories is null),
            "An Android backup retains unknown calories in the custom library");
        string windowsCopy = Path.Combine(directory, "custom-food-windows-restored.sqlite");
        using (var copy = Open(windowsCopy)) windows.BackupDatabase(copy);
        var recovered = new AndroidDiaryImport(windowsCopy);
        Check(recovered.HasReviewedSharedFile(androidFile.Fingerprint) && recovered.PreviewTransfer(fromAndroid).CustomFoods.Length == 0,
            "A Windows snapshot retains custom food identity and review history");

        AndroidDiaryFile PhoneExport() => phone.ReadDiaryTransfer(day, day, includeDiary: false, includeCustomFoods: true);
        AndroidDiaryFile WindowsExport() => importer.ReadForExport(day, day, includeDiary: false, includeCustomFoods: true);
        AndroidDiaryFile RoundTrip(AndroidDiaryFile transfer, DiaryTransferSource source) => Unlock(Protect(transfer, source, passphrase), source, passphrase);
        static IReadOnlyDictionary<Guid, CustomFoodChoice> Choices(IEnumerable<CustomFoodChange> changes, bool useIncoming = true) =>
            changes.ToDictionary(change => change.Incoming.Id, change => new CustomFoodChoice(change, useIncoming));
    }
}
