using CalorieContext.Core;
using CalorieContext.Mobile;
using NutritionDiary.Wpf;
using MobileEntry = CalorieContext.Mobile.DiaryEntry;

internal static partial class AndroidDiaryTransferChecks
{
    private static void CheckMealDraftExchange(string directory)
    {
        const string passphrase = "Meal Planner round trip phrase";
        var day = new DateOnly(2026, 12, 20);
        var otherDay = day.AddDays(1);
        string phonePath = Path.Combine(directory, "meal-draft-android.sqlite");
        string windowsPath = Path.Combine(directory, "meal-draft-windows.sqlite");
        var phone = new DiaryStore(phonePath);
        phone.Save(new MobileEntry(0, otherDay, "Dinner", "Other Android draft", 20, null, new(20, null, null, null)), EntryDestination.Draft);
        using (var old = Open(phonePath))
            Execute(old, "DROP TABLE meal_draft_versions; DROP TABLE meal_draft_reviews; PRAGMA user_version=25;");

        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        Execute(windows, """
            INSERT INTO meal_plan_entries(day,meal,name,serving,quantity,calories,sodium,oxalate) VALUES
                ('2026-12-20','Lunch','Fixture soup','1 bowl',1.5,300,450,6),
                ('2026-12-20','Snacks','Carrot','g',40,20,12,NULL),
                ('2026-12-21','Dinner','Other Windows draft','g',35,22,NULL,NULL);
            """);
        var importer = new AndroidDiaryImport(windowsPath);
        var original = WindowsExport();
        var sent = original.MealDrafts.Single();
        Check(original.HasContents && !original.HasDiaryContents && original.Targets is null && original.SavedMeals.Length == 0 &&
            sent.Draft.Day == day && sent.Draft.Foods is
            [{ Meal: "Lunch", Food: { Name: "Fixture soup", Serving: "1 bowl", Quantity: 1.5, Nutrition.Sodium: 450, Oxalate: 6 } },
             { Meal: "Snacks", Food: { Name: "Carrot", Serving: "g", Quantity: 40 } }],
            "The selected date carries ordered foods, servings, and recorded nutrition independently of the diary");
        Equal(sent.Revision, WindowsExport().MealDrafts.Single().Revision, "The unchanged draft keeps its revision");

        var windowsFile = ReadLocked(Protect(original, DiaryTransferSource.Windows, passphrase));
        using var fromWindows = WindowsBackup.FromDiaryTransfer(windowsFile.Unlock(DiaryTransferSource.Windows, passphrase));
        var add = phone.PreviewImport(fromWindows, windowsFile.Fingerprint).MealDraftChanges;
        Check(add.Single().CanAdd && !phone.HasReviewedSharedFile(windowsFile.Fingerprint), "Android previews the new date before saving it");
        Equal(1, phone.Import(fromWindows, useTargets: false, sections: WindowsImportSections.MealDrafts,
            sharedFileFingerprint: windowsFile.Fingerprint, mealDraftChoices: Choices(add)).MealDrafts.Added, "Android accepts the new draft");
        var imported = phone.ReadMealPlan(day);
        Check(imported.Logged.Count == 0 && imported.Draft.Count == 2 &&
            phone.ReadMealPlan(otherDay).Draft.Single().Name == "Other Android draft",
            "Applying the date leaves the diary and other draft dates alone");

        var carrot = imported.Draft.Single(food => food.Name == "Carrot");
        phone.Save(carrot with { Grams = 80, Nutrition = carrot.Nutrition.Scale(2) }, EntryDestination.Draft);
        var editedExport = PhoneExport();
        var edited = editedExport.MealDrafts.Single();
        Check(edited.Revision != sent.Revision && edited.Draft.Day == day && edited.Draft.Foods[1].Food is
            { Quantity: 80, Nutrition.Sodium: 24, Nutrition.Calories: 40 }, "An Android portion edit sends a new revision with scaled nutrition");
        var androidFile = ReadLocked(Protect(editedExport, DiaryTransferSource.Android, passphrase));
        var fromAndroid = androidFile.Unlock(DiaryTransferSource.Android, passphrase);
        var stale = importer.PreviewTransfer(fromAndroid, androidFile.Fingerprint).MealDrafts;
        var review = new MealDraftReviewItem(stale.Single(), "Windows", "Android", useIncoming: false);
        Check(review is { SelectedIndex: 0, Change.CanAdd: false } && review.Comparison.Any(row =>
            row.Label == "Food 2" && row.Local.Contains("40 g") && row.Incoming.Contains("80 g")),
            "A conflicting draft shows the old and new portions and initially keeps the local date");
        Execute(windows, "UPDATE meal_plan_entries SET sodium=475 WHERE name='Fixture soup';");
        Throws<AndroidDiaryReviewRequiredException>(() => importer.Apply(fromAndroid, new HashSet<Guid>(),
            mealDraftChoices: Choices(stale)), "Windows requires a fresh comparison after an intervening edit");
        var refreshed = importer.PreviewTransfer(fromAndroid).MealDrafts;
        var applied = importer.Apply(fromAndroid, new HashSet<Guid>(), sharedFileFingerprint: androidFile.Fingerprint,
            mealDraftChoices: Choices(refreshed));
        Equal(1, applied.MealDrafts.Updated, "Windows applies the selected draft date in one operation");
        var returned = WindowsExport().MealDrafts.Single();
        Check(returned.Revision == edited.Revision && returned.Draft.Foods.SequenceEqual(edited.Draft.Foods),
            "The accepted date keeps its revision and complete food snapshots on Windows");
        Equal(0L, (long)Scalar(windows, "SELECT COUNT(*) FROM entries;"), "A Windows draft import never logs a food");

        Equal(2, phone.AddPlanToDiary(day, phone.ReadMealPlan(day).Draft), "Android logs the accepted draft once");
        Check(phone.ReadDay(day) is
            [{ Serving: "1 bowl", Quantity: 1.5, Nutrition.Details.Sodium: 450, Nutrition.Details.Oxalate: 6 },
             { Grams: 80, Nutrition.Calories: 40, Nutrition.Details.Sodium: 24 }] &&
            phone.ReadMealPlan(day).Draft.Count == 0, "The logged rows retain amounts and the draft is consumed");
        Equal(0, phone.PreviewImport(fromWindows).MealDraftChanges.Count, "Reopening the original file cannot recreate the completed draft");
        var clearedExport = PhoneExport();
        Check(clearedExport.MealDrafts.Single() is { Draft.Foods.Length: 0, Revision: var cleared } && cleared != edited.Revision,
            "Logging an exchanged draft can send its cleared state");
        var clearedTransfer = Unlock(Protect(clearedExport, DiaryTransferSource.Android, passphrase), DiaryTransferSource.Android, passphrase);
        var clear = importer.PreviewTransfer(clearedTransfer).MealDrafts;
        Equal(1, importer.Apply(clearedTransfer, new HashSet<Guid>(), mealDraftChoices: Choices(clear)).MealDrafts.Cleared,
            "Windows can accept a cleared date while leaving other dates intact");
        Equal(1L, (long)Scalar(windows, "SELECT COUNT(*) FROM meal_plan_entries WHERE day='2026-12-21';"),
            "Applying a cleared draft affects only its date");
        Equal(0, importer.PreviewTransfer(fromAndroid).MealDrafts.Length, "Reopening the older Windows-reviewed revision leaves the draft clear");

        using var backupFile = new MemoryStream();
        phone.ExportBackup(backupFile, directory, DateTimeOffset.UtcNow);
        backupFile.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(backupFile, directory);
        var restored = new DiaryStore(Path.Combine(directory, "meal-draft-android-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        Check(restored.ReadMealPlan(day).Draft.Count == 0 && restored.ReadDay(day).Count == 2 &&
            restored.HasReviewedSharedFile(windowsFile.Fingerprint) && restored.PreviewImport(fromWindows).MealDraftChanges.Count == 0,
            "Android backup restores completed drafts, diary entries, and review history");

        var portion = carrot with { Id = 0 };
        restored.Save(portion, EntryDestination.Draft);
        MealDraftTransfer ExportRestored() => restored.ReadDiaryTransfer(day, day, includeDiary: false,
            includeMealDrafts: true).MealDrafts.Single();
        var previous = ExportRestored();
        var single = restored.ReadMealPlan(day).Draft.Single();
        Check(restored.TryChangeEntry(single, null, EntryDestination.Draft, restored.EntryGeneration),
            "Remove the final planned food directly from its portion editor");
        restored.Save(portion, EntryDestination.Draft);
        var recreated = ExportRestored();
        Check(previous.Revision != recreated.Revision && previous.Draft.Foods.SequenceEqual(recreated.Draft.Foods)
            && restored.ReadDay(day).Count == 2,
            "Recreating the same draft after removing its last food sends a fresh revision without touching logged foods");

        using var windowsCopy = Open(Path.Combine(directory, "meal-draft-windows-restored.sqlite"));
        windows.BackupDatabase(windowsCopy);
        var recovered = new AndroidDiaryImport(windowsCopy.DataSource);
        Check(recovered.HasReviewedSharedFile(androidFile.Fingerprint) && recovered.PreviewTransfer(fromAndroid).MealDrafts.Length == 0,
            "Windows backup retains draft reviews after a clear");
        Throws<InvalidDataException>(() => Protect(original with { MealDrafts = [sent, sent] }, DiaryTransferSource.Windows, passphrase),
            "A transfer cannot specify two drafts for the same date");

        AndroidDiaryFile PhoneExport() => phone.ReadDiaryTransfer(day, day, includeDiary: false, includeMealDrafts: true);
        AndroidDiaryFile WindowsExport() => importer.ReadForExport(day, day, includeDiary: false, includeMealDrafts: true);
        static IReadOnlyDictionary<DateOnly, MealDraftChoice> Choices(IEnumerable<MealDraftChange> changes) =>
            changes.ToDictionary(change => change.Day, change => new MealDraftChoice(change, true));
    }
}
