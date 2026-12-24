using Android.Content;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

public partial class BackupImportPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> selectDay;
    private readonly bool encryptedDiary;
    private readonly SharedDiaryDocument? sharedDocument;
    private AndroidUri? lockedDocument;
    private WindowsBackup? backup;
    private ImportPreview? preview;
    private ImportResult? result;
    private IReadOnlyDictionary<Guid, WindowsDiaryChoice>? choices;
    private IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? waterChoices;
    private IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? noteChoices;
    private IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? weightChoices;
    private IReadOnlyDictionary<Guid, ActivityDiaryChoice>? activityChoices;
    private IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>? targetChoices;
    private IReadOnlyDictionary<Guid, CustomFoodChoice>? customFoodChoices;
    private IReadOnlyDictionary<Guid, SavedMealChoice>? savedMealChoices;
    private IReadOnlyList<CalendarChoice>? calendarChoices;
    private IReadOnlyDictionary<DateOnly, MealDraftChoice>? mealDraftChoices;
    private bool busy;
    private bool reviewOpening;
    internal Action? ImportCompleted { get; init; }

    internal BackupImportPage(DiaryStore diary, Action<DateOnly> selectDay, bool encryptedDiary = false,
        SharedDiaryDocument? sharedDocument = null)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        this.encryptedDiary = encryptedDiary || sharedDocument is not null;
        this.sharedDocument = sharedDocument;
        InitializeComponent();
        if (this.encryptedDiary)
        {
            Title = "Import encrypted diary";
            ResetPreview();
            Instructions.Text = "Choose the encrypted diary file you exported from CalorieContext for Windows.";
            TargetSection.IsVisible = false;
            UnlockPassphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
            if (sharedDocument is not null)
            {
                ChooseButton.IsVisible = Instructions.IsVisible = false;
                OpenLockedDocument(null, sharedDocument.Name);
            }
        }
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    internal PremiumFeature RequiredAccess => encryptedDiary ? PremiumFeature.Transfer : PremiumFeature.RestoreWindows;
    private string? SharedFingerprint => sharedDocument?.Contents.Fingerprint;

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (!busy && !Navigation.NavigationStack.Contains(this))
        {
            ClearLockedDocument();
            ClearBackup();
        }
    }

    private async void PickClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;

        if (!await PremiumAccess.RequireAsync(this, RequiredAccess)) return;
        SetBusy(true);
        AndroidUri? document = null;
        try
        {
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");
            document = await (encryptedDiary ? activity.PickDocumentAsync() : activity.PickBackupAsync());
            if (document is null || !IsTopPage || !await PremiumAccess.RequireAsync(this, RequiredAccess))
                return;

            ResetPreview();
            if (encryptedDiary)
            {
                OpenLockedDocument(document, AndroidFileDocument.ReadName(document, "Selected diary file"));
                document = null;
                return;
            }

            ShowStatus("Checking the backup…");
            string cache = FileSystem.CacheDirectory;
            var (name, selected, summary) = await Task.Run(() =>
            {
                var (fileName, contents) = ReadBackup(document, cache);
                try { return (fileName, contents, diary.PreviewImport(contents)); }
                catch
                {
                    contents.Dispose();
                    throw;
                }
            });
            if (!IsTopPage)
            {
                selected.Dispose();
                return;
            }
            ShowPreview(name, selected, summary);
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.SecurityException)
        {
            ShowStatus(encryptedDiary ? "The diary file could not be opened. Choose it again."
                : "The backup could not be opened. Choose a CalorieContext backup ZIP and try again.");
        }
        catch (SqliteException)
        {
            ShowStatus("The backup diary could not be read or compared with this device's diary. Try another backup.");
        }
        finally
        {
            document?.Dispose();
            SetBusy(false);
        }
    }

    private void OpenLockedDocument(AndroidUri? document, string name)
    {
        lockedDocument = document;
        FileToUnlock.Text = name;
        UnlockSection.IsVisible = true;
        Heading.Text = "Unlock diary";
        ChooseButton.Text = "Choose another file";
        Status.IsVisible = false;
    }

    private async void UnlockClicked(object? sender, EventArgs e)
    {
        if (busy || !UnlockSection.IsVisible || (lockedDocument is null && sharedDocument is null))
            return;
        if (!await PremiumAccess.RequireAsync(this, RequiredAccess)) return;
        string passphrase = UnlockPassphrase.Text ?? "";
        if (!EncryptedDiaryFile.CanUnlock(passphrase))
        {
            ShowStatus("Enter the passphrase for the diary file.");
            return;
        }

        string name = FileToUnlock.Text;
        var document = lockedDocument;
        UnlockPassphrase.Text = "";
        SetBusy(true);
        ShowStatus("Unlocking diary…");
        try
        {
            var (contents, summary) = await Task.Run(() =>
            {
                var file = ReadEncryptedDiary(document, passphrase);
                var selected = WindowsBackup.FromDiaryTransfer(file);
                return (selected, diary.PreviewImport(selected, SharedFingerprint));
            });
            ClearLockedDocument();
            if (IsTopPage)
                ShowPreview(name, contents, summary);
            else
                contents.Dispose();
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException
            or Java.IO.IOException or Java.Lang.SecurityException or CryptographicException or PlatformNotSupportedException)
        {
            ShowStatus(sharedDocument is null ? "The diary file could not be unlocked. Choose it again and retry."
                : "The diary file could not be opened. Go back and check the shared folder again.");
        }
        finally { SetBusy(false); }
    }

    private AndroidDiaryFile ReadEncryptedDiary(AndroidUri? document, string passphrase)
    {
        if (sharedDocument is { } shared)
            return shared.Contents.Unlock(DiaryTransferSource.Windows, passphrase);
        using var stream = AndroidFileDocument.OpenRead(document
            ?? throw new IOException("The diary file is unavailable."));
        return EncryptedDiaryFile.Read(stream, DiaryTransferSource.Windows, passphrase);
    }

    private static (string Name, WindowsBackup Contents) ReadBackup(AndroidUri document, string cache)
    {
        var (name, contents) = AndroidFileDocument.Open(document);
        using var stream = contents;
        return (name, WindowsBackupReader.Read(stream, cache));
    }

    private void ResetPreview()
    {
        ClearLockedDocument();
        ClearBackup();
        preview = null;
        choices = null;
        waterChoices = null;
        noteChoices = null;
        weightChoices = null;
        activityChoices = null;
        targetChoices = null;
        customFoodChoices = null;
        savedMealChoices = null;
        calendarChoices = null;
        mealDraftChoices = null;
        Review.IsVisible = false;
        ContinueButton.IsVisible = false;
        Heading.Text = encryptedDiary ? "Choose a diary file" : "Choose a backup";
        Instructions.IsVisible = true;
        ChooseButton.Text = encryptedDiary ? "Choose encrypted file" : "Choose backup ZIP";
    }

    private void ClearLockedDocument()
    {
        lockedDocument?.Dispose();
        lockedDocument = null;
        UnlockPassphrase.Text = "";
        UnlockSection.IsVisible = false;
    }

    private void ClearBackup()
    {
        backup?.Dispose();
        backup = null;
    }

    private void ShowPreview(string fileName, WindowsBackup selected, ImportPreview summary, bool preserveSelections = false)
    {
        var previousSections = SelectedSections;
        bool previousTargets = IncludeTargets;
        backup = selected;
        preview = summary;
        choices = null;
        waterChoices = null;
        noteChoices = null;
        weightChoices = null;
        activityChoices = null;
        targetChoices = null;
        customFoodChoices = null;
        savedMealChoices = null;
        calendarChoices = null;
        mealDraftChoices = null;
        Heading.Text = encryptedDiary ? "Review encrypted diary" : "Review backup";
        Instructions.IsVisible = false;
        ChooseButton.Text = encryptedDiary ? "Choose another file" : "Choose another ZIP";
        Status.IsVisible = false;
        FileName.Text = fileName;
        DiarySection.IsVisible = selected.FirstDay.HasValue || !selected.HasUndatedContents && selected.MealDrafts.Count == 0;
        DateRange.Text = (selected.FirstDay, selected.LastDay) switch
        {
            (DateOnly first, DateOnly last) when first == last => first.ToString("D"),
            (DateOnly first, DateOnly last) => $"{first:d} – {last:d}",
            _ => "No diary entries in this file."
        };
        NewEntries.Text = $"{summary.NewEntries:N0}";
        AlreadyImported.Text = $"{summary.AlreadyImported:N0}";
        UseDiary.IsToggled = UseDiary.IsEnabled = summary.NewEntries + summary.EntriesToLink + summary.DiaryChanges.Count > 0;
        DiaryLinkCount.IsVisible = summary.EntriesToLink > 0;
        DiaryLinkCount.Text = $"{summary.EntriesToLink:N0} existing {(summary.EntriesToLink == 1 ? "entry" : "entries")} to link";
        ReviewDifferences.IsVisible = DiaryChangeCount.IsVisible = summary.DiaryChanges.Count > 0;
        ShowChoiceCount(summary.DiaryChanges.Count);
        WaterSection.IsVisible = selected.Water.Count > 0;
        WaterOption.IsVisible = ReviewWater.IsVisible = summary.WaterChanges.Count > 0;
        UseWater.IsToggled = summary.WaterChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Water));
        ShowWaterChoiceCount(summary.WaterChanges.Count);
        NotesSection.IsVisible = selected.Notes.Count > 0;
        NotesOption.IsVisible = ReviewNotes.IsVisible = summary.NoteChanges.Count > 0;
        UseNotes.IsToggled = summary.NoteChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Notes));
        ShowNoteChoiceCount(summary.NoteChanges.Count);
        WeightsSection.IsVisible = selected.Weights.Count > 0;
        WeightsOption.IsVisible = ReviewWeights.IsVisible = summary.WeightChanges.Count > 0;
        UseWeights.IsToggled = summary.WeightChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Weights));
        ShowWeightChoiceCount(summary.WeightChanges.Count);
        ActivitiesSection.IsVisible = selected.Activities.Count > 0;
        ActivitiesOption.IsVisible = ReviewActivities.IsVisible = summary.ActivityChanges.Count > 0;
        UseActivities.IsToggled = summary.ActivityChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Activities));
        ShowActivityChoiceCount(summary.ActivityChanges.Count);
        DailyTargetsSection.IsVisible = selected.TransferTargets is not null;
        DailyTargetsOption.IsVisible = ReviewDailyTargets.IsVisible = summary.TargetChanges.Count > 0;
        UseDailyTargets.IsToggled = summary.TargetChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.DailyTargets));
        ShowTargetChoiceCount(summary.TargetChanges.Count);
        CustomFoodsSection.IsVisible = selected.CustomFoods.Count > 0;
        CustomFoodsOption.IsVisible = ReviewCustomFoods.IsVisible = summary.CustomFoodChanges.Count > 0;
        UseCustomFoods.IsToggled = summary.CustomFoodChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.CustomFoods));
        ShowCustomFoodChoiceCount(summary.CustomFoodChanges.Count);
        SavedMealsSection.IsVisible = selected.SavedMeals.Count > 0;
        SavedMealsOption.IsVisible = ReviewSavedMeals.IsVisible = summary.SavedMealChanges.Count > 0;
        UseSavedMeals.IsToggled = summary.SavedMealChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.SavedMeals));
        ShowSavedMealChoiceCount(summary.SavedMealChanges.Count);
        MealDraftsSection.IsVisible = selected.MealDrafts.Count > 0;
        MealDraftsOption.IsVisible = ReviewMealDrafts.IsVisible = summary.MealDraftChanges.Count > 0;
        UseMealDrafts.IsToggled = summary.MealDraftChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.MealDrafts));
        ShowMealDraftChoiceCount(summary.MealDraftChanges.Count);
        CalendarSection.IsVisible = selected.Calendar.Length > 0;
        CalendarOption.IsVisible = ReviewCalendar.IsVisible = summary.CalendarChanges.Length > 0;
        UseCalendar.IsToggled = summary.CalendarChanges.Length > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Calendar));
        ShowCalendarChoiceCount(summary.CalendarChanges.Length);
        HealthSections.IsVisible = summary.Labs.Total + summary.MedicationNotes.Total + summary.Documents.Total > 0;
        ShowOption(LabOption, UseLabs, LabCounts, summary.Labs);
        ShowOption(MedicationOption, UseMedication, MedicationCounts, summary.MedicationNotes);
        ShowOption(DocumentOption, UseDocuments, DocumentCounts, summary.Documents);

        var targets = selected.Targets;
        bool changeTargets = targets.WouldChange(summary.CurrentTargets);
        NoTargets.IsVisible = !targets.HasValues;
        TargetValues.IsVisible = targets.HasValues;
        Calories.Text = $"Calories  {Nutrition.FormatCalories(targets.Calories)}";
        Protein.Text = $"Protein  {Nutrition.FormatGrams(targets.Protein)}";
        Carbs.Text = $"Carbs  {Nutrition.FormatGrams(targets.Carbs)}";
        Fat.Text = $"Fat  {Nutrition.FormatGrams(targets.Fat)}";
        TargetOption.IsVisible = changeTargets;
        UseTargets.IsToggled = changeTargets && !summary.CurrentTargets.HasValues;
        TargetStatus.IsVisible = targets.HasValues && (!changeTargets || summary.CurrentTargets.HasValues);
        TargetStatus.Text = changeTargets
            ? "This updates the matching targets on this device."
            : "These targets are already set on this device.";
        if (preserveSelections)
        {
            UseDiary.IsToggled = UseDiary.IsEnabled && previousSections.HasFlag(WindowsImportSections.Diary);
            UseLabs.IsToggled = UseLabs.IsEnabled && previousSections.HasFlag(WindowsImportSections.Labs);
            UseMedication.IsToggled = UseMedication.IsEnabled && previousSections.HasFlag(WindowsImportSections.MedicationNotes);
            UseDocuments.IsToggled = UseDocuments.IsEnabled && previousSections.HasFlag(WindowsImportSections.Documents);
            UseTargets.IsToggled = changeTargets && previousTargets;
        }
        Review.IsVisible = true;
        ContinueButton.IsVisible = true;
        SemanticScreenReader.Default.Announce("File ready to review. Choose which records to import.");
    }

    private async void ReviewDifferencesClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { DiaryChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new WindowsDiaryReviewPage(summary.DiaryChanges, choices, selected =>
            {
                choices = selected;
                ShowChoiceCount(summary.DiaryChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowChoiceCount(int count) => DiaryChangeCount.Text = choices is null
        ? $"{count:N0} {(count == 1 ? "difference" : "differences")} to review"
        : $"{choices.Values.Count(choice => choice.UseWindows):N0} use Windows · {choices.Values.Count(choice => !choice.UseWindows):N0} keep Android";

    private async void ReviewWaterClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { WaterChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new WaterDiaryReviewPage(diary.ReadProfileSettings().Unit, summary.WaterChanges, waterChoices, selected =>
            {
                waterChoices = selected;
                ShowWaterChoiceCount(summary.WaterChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowWaterChoiceCount(int count) => WaterCounts.Text = count == 0 ? "The water totals match your diary."
        : waterChoices is null ? $"{count:N0} {(count == 1 ? "day" : "days")} to review"
        : $"{waterChoices.Values.Count(choice => choice.UseIncoming):N0} use Windows · {waterChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private async void ReviewNotesClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { NoteChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new DiaryNoteReviewPage(summary.NoteChanges, noteChoices, selected =>
            {
                noteChoices = selected;
                ShowNoteChoiceCount(summary.NoteChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowNoteChoiceCount(int count) => NoteCounts.Text = count == 0 ? "The notes match your diary."
        : noteChoices is null ? $"{count:N0} {(count == 1 ? "date" : "dates")} to review"
        : $"{noteChoices.Values.Count(choice => choice.UseIncoming):N0} use Windows · {noteChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private async void ReviewWeightsClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { WeightChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new WeightDiaryReviewPage(summary.WeightChanges, weightChoices, selected =>
            {
                weightChoices = selected;
                ShowWeightChoiceCount(summary.WeightChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowWeightChoiceCount(int count) => WeightCounts.Text = count == 0 ? "The weight check-ins match your diary."
        : weightChoices is null ? $"{count:N0} {(count == 1 ? "date" : "dates")} to review"
        : $"{weightChoices.Values.Count(choice => choice.UseIncoming):N0} use Windows · {weightChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private async void ReviewActivitiesClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { ActivityChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new ActivityDiaryReviewPage(summary.ActivityChanges, activityChoices, selected =>
            {
                activityChoices = selected;
                ShowActivityChoiceCount(summary.ActivityChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowActivityChoiceCount(int count) => ActivityCounts.Text = count == 0 ? "The activities match your diary."
        : activityChoices is null ? $"{count:N0} {(count == 1 ? "activity" : "activities")} to review"
        : $"{activityChoices.Values.Count(choice => choice.UseIncoming):N0} use Windows · {activityChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private async void ReviewDailyTargetsClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { TargetChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new TargetDiaryReviewPage(summary.TargetChanges, targetChoices, selected =>
            {
                targetChoices = selected;
                ShowTargetChoiceCount(summary.TargetChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowTargetChoiceCount(int count) => DailyTargetCounts.Text = count == 0 ? "The daily targets match your settings."
        : targetChoices is null ? $"{count:N0} {(count == 1 ? "target" : "targets")} to review"
        : $"{targetChoices.Values.Count(choice => choice.UseIncoming):N0} change · {targetChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private async void ReviewCustomFoodsClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { CustomFoodChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new CustomFoodReviewPage(summary.CustomFoodChanges, customFoodChoices, selected =>
            {
                customFoodChoices = selected;
                ShowCustomFoodChoiceCount(summary.CustomFoodChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowCustomFoodChoiceCount(int count) => CustomFoodCounts.Text = count == 0 ? "These custom foods are up to date."
        : customFoodChoices is null ? $"{count:N0} custom {(count == 1 ? "food" : "foods")} to review"
        : $"{customFoodChoices.Count:N0} {(count == 1 ? "choice" : "choices")} ready";

    private async void ReviewSavedMealsClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { SavedMealChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new SavedMealTransferReviewPage(summary.SavedMealChanges, savedMealChoices, selected =>
            {
                savedMealChoices = selected;
                ShowSavedMealChoiceCount(summary.SavedMealChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowSavedMealChoiceCount(int count) => SavedMealCounts.Text = count == 0 ? "These saved meals are up to date."
        : savedMealChoices is null ? $"{count:N0} saved {(count == 1 ? "meal" : "meals")} to review"
        : $"{savedMealChoices.Count:N0} {(count == 1 ? "choice" : "choices")} ready";

    private async void ReviewMealDraftsClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { MealDraftChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new MealDraftReviewPage(summary.MealDraftChanges, mealDraftChoices, selected =>
            {
                mealDraftChoices = selected;
                ShowMealDraftChoiceCount(summary.MealDraftChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private async void ReviewCalendarClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { CalendarChanges.Length: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new CalendarReviewPage(summary.CalendarChanges, calendarChoices, selected =>
            {
                calendarChoices = selected;
                ShowCalendarChoiceCount(summary.CalendarChanges.Length);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowCalendarChoiceCount(int count) => CalendarCounts.Text = CalendarReviewRow.Counts(count, calendarChoices);

    private void ShowMealDraftChoiceCount(int count) => MealDraftCounts.Text = count == 0 ? "These Meal Planner drafts are up to date."
        : mealDraftChoices is null ? $"{count:N0} {(count == 1 ? "date" : "dates")} to review"
        : $"{mealDraftChoices.Count:N0} {(count == 1 ? "choice" : "choices")} ready";

    private static void ShowOption(Grid option, Switch choice, Label counts, ImportCounts records)
    {
        option.IsVisible = records.Total > 0;
        choice.IsToggled = choice.IsEnabled = records.Added > 0;
        counts.Text = records.Added == 0 ? $"{records.Skipped:N0} already imported"
            : $"{records.Added:N0} to add · {records.Skipped:N0} already imported";
    }

    private void SelectionChanged(object? sender, ToggledEventArgs e) => UpdateAction();

    private bool IncludeTargets => TargetOption.IsVisible && UseTargets.IsToggled;

    private WindowsImportSections SelectedSections =>
        (UseDiary.IsToggled ? WindowsImportSections.Diary : 0) |
        (UseWater.IsToggled ? WindowsImportSections.Water : 0) |
        (UseNotes.IsToggled ? WindowsImportSections.Notes : 0) |
        (UseWeights.IsToggled ? WindowsImportSections.Weights : 0) |
        (UseActivities.IsToggled ? WindowsImportSections.Activities : 0) |
        (UseDailyTargets.IsToggled ? WindowsImportSections.DailyTargets : 0) |
        (UseCustomFoods.IsToggled ? WindowsImportSections.CustomFoods : 0) |
        (UseSavedMeals.IsToggled ? WindowsImportSections.SavedMeals : 0) |
        (UseCalendar.IsToggled ? WindowsImportSections.Calendar : 0) |
        (UseMealDrafts.IsToggled ? WindowsImportSections.MealDrafts : 0) |
        (UseLabs.IsToggled ? WindowsImportSections.Labs : 0) |
        (UseMedication.IsToggled ? WindowsImportSections.MedicationNotes : 0) |
        (UseDocuments.IsToggled ? WindowsImportSections.Documents : 0);

    private void UpdateAction()
    {
        if (result is not null)
        {
            ContinueButton.IsEnabled = !busy;
            return;
        }

        if (preview is not { } summary)
        {
            ContinueButton.IsEnabled = false;
            return;
        }
        var sections = SelectedSections;
        if (MissingReview(summary, sections) is string message)
        {
            ContinueButton.IsEnabled = false;
            ContinueButton.Text = message;
            return;
        }
        ContinueButton.IsEnabled = !busy && (sections != 0 || IncludeTargets);
        int healthToAdd = summary.Labs.Added + summary.MedicationNotes.Added + summary.Documents.Added;
        int alreadyImported = summary.AlreadyImported + summary.Labs.Skipped + summary.MedicationNotes.Skipped + summary.Documents.Skipped;
        ContinueButton.Text = sections switch
        {
            WindowsImportSections.Diary when summary.DiaryChanges.Count > 0 && summary.NewEntries + summary.EntriesToLink == 0 && !IncludeTargets
                => "Apply diary choices",
            WindowsImportSections.Diary when summary.DiaryChanges.Count > 0 => "Import selected",
            WindowsImportSections.Diary when IncludeTargets => "Import selected",
            WindowsImportSections.Diary when summary.EntriesToLink > 0 && summary.NewEntries == 0 => "Link diary entries",
            WindowsImportSections.Diary when summary.EntriesToLink > 0 => "Import and link diary entries",
            WindowsImportSections.Diary when summary.NewEntries == 1 => "Import 1 entry",
            WindowsImportSections.Diary => $"Import {summary.NewEntries:N0} entries",
            WindowsImportSections.Water when !IncludeTargets => "Apply water choices",
            WindowsImportSections.Notes when !IncludeTargets => "Apply note choices",
            WindowsImportSections.Weights when !IncludeTargets => "Apply weight choices",
            WindowsImportSections.Activities when !IncludeTargets => "Apply activity choices",
            WindowsImportSections.DailyTargets when !IncludeTargets => "Apply target choices",
            WindowsImportSections.CustomFoods when !IncludeTargets => "Apply food choices",
            WindowsImportSections.SavedMeals when !IncludeTargets => "Apply meal choices",
            WindowsImportSections.Calendar => "Apply target choices",
            WindowsImportSections.MealDrafts when !IncludeTargets => "Apply draft choices",
            not 0 => "Import selected",
            _ when IncludeTargets => "Import targets",
            _ when summary.NewEntries + summary.EntriesToLink + summary.DiaryChanges.Count + summary.WaterChanges.Count +
                summary.NoteChanges.Count + summary.WeightChanges.Count + summary.ActivityChanges.Count + summary.TargetChanges.Count +
                summary.CustomFoodChanges.Count + summary.SavedMealChanges.Count + summary.MealDraftChanges.Count + summary.CalendarChanges.Length > 0 ||
                healthToAdd > 0 || TargetOption.IsVisible
                => "Choose what to import",
            _ when backup?.Calendar.Length > 0 => "Targets up to date",
            _ when backup?.MealDrafts.Count > 0 => "Meal drafts up to date",
            _ when backup?.SavedMeals.Count > 0 => "Saved meals up to date",
            _ when backup?.CustomFoods.Count > 0 => "Custom foods up to date",
            _ when alreadyImported > 0 || backup?.Water.Count > 0 || backup?.Notes.Count > 0 || backup?.Weights.Count > 0 ||
                backup?.Activities.Count > 0 || backup?.TransferTargets is not null
                => encryptedDiary ? "Diary already imported" : "Backup already imported",
            _ => "Nothing to import"
        };
    }

    private string? MissingReview(ImportPreview summary, WindowsImportSections sections)
    {
        if (sections.HasFlag(WindowsImportSections.Notes) && summary.NoteChanges.Count > 0 && noteChoices is null)
            return "Review diary notes first";
        if (sections.HasFlag(WindowsImportSections.Water) && summary.WaterChanges.Count > 0 && waterChoices is null)
            return "Review water totals first";
        if (sections.HasFlag(WindowsImportSections.Diary) && summary.DiaryChanges.Count > 0 && choices is null)
            return "Review diary differences first";
        if (sections.HasFlag(WindowsImportSections.Weights) && summary.WeightChanges.Count > 0 && weightChoices is null)
            return "Review weight check-ins first";
        if (sections.HasFlag(WindowsImportSections.Activities) && summary.ActivityChanges.Count > 0 && activityChoices is null)
            return "Review activities first";
        if (sections.HasFlag(WindowsImportSections.DailyTargets) && summary.TargetChanges.Count > 0 && targetChoices is null)
            return "Review daily targets first";
        if (sections.HasFlag(WindowsImportSections.CustomFoods) && summary.CustomFoodChanges.Count > 0 && customFoodChoices is null)
            return "Review custom foods first";
        if (sections.HasFlag(WindowsImportSections.SavedMeals) && summary.SavedMealChanges.Count > 0 && savedMealChoices is null)
            return "Review saved meals first";
        if (sections.HasFlag(WindowsImportSections.Calendar) && summary.CalendarChanges.Length > 0 && calendarChoices is null)
            return "Review targets first";
        if (sections.HasFlag(WindowsImportSections.MealDrafts) && summary.MealDraftChanges.Count > 0 && mealDraftChoices is null)
            return "Review meal drafts first";
        return null;
    }

    private async void ContinueClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;

        if (result is not null)
        {
            if (result.LatestDiaryDay is DateOnly day)
                selectDay(day);
            // Direct encrypted imports sit above the transfer page. Shared
            // imports return to the folder so another file can be reviewed.
            if (encryptedDiary && sharedDocument is null)
                await Navigation.PopToRootAsync(false);
            else
                await Navigation.PopAsync();
            return;
        }

        if (backup is not { } selected || preview is not { } summary)
            return;
        if (!await PremiumAccess.RequireAsync(this, RequiredAccess)) return;

        bool useTargets = IncludeTargets;
        var sections = SelectedSections;
        if ((sections == 0 && !useTargets) || MissingReview(summary, sections) is not null)
            return;
        var decisions = choices;
        var waterDecisions = waterChoices;
        var noteDecisions = noteChoices;
        var weightDecisions = weightChoices;
        var activityDecisions = activityChoices;
        var targetDecisions = targetChoices;
        var customFoodDecisions = customFoodChoices;
        var savedMealDecisions = savedMealChoices;
        var calendarDecisions = calendarChoices;
        var mealDraftDecisions = mealDraftChoices;
        SetBusy(true);
        ShowStatus("Importing…");
        try
        {
            var imported = await Task.Run(() => diary.Import(selected, useTargets, sections, decisions, SharedFingerprint,
                waterDecisions, noteDecisions, weightDecisions, activityDecisions, targetDecisions, customFoodDecisions, savedMealDecisions,
                mealDraftDecisions, calendarDecisions));
            sharedDocument?.Folder.MarkImported();
            ImportCompleted?.Invoke();
            ClearBackup();
            if (IsTopPage)
                ShowResult(imported);
        }
        catch (DiaryReviewRequiredException)
        {
            try
            {
                var latest = await Task.Run(() => diary.PreviewImport(selected, SharedFingerprint));
                if (IsTopPage)
                {
                    ShowPreview(FileName.Text, selected, latest, preserveSelections: true);
                    ShowStatus("Local records changed. Review the refreshed preview before importing.");
                }
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
            {
                ResetPreview();
                ShowStatus(sharedDocument is null ? "The diary could not be compared. Choose the file to try again."
                    : "The diary could not be compared. Go back and check the shared folder again.");
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        {
            ShowStatus("The import could not be completed. Try again.");
        }
        finally
        {
            SetBusy(false);
            if (!IsTopPage)
                ClearBackup();
        }
    }

    private void ShowResult(ImportResult imported)
    {
        result = imported;
        Heading.Text = "Import complete";
        ChooseButton.IsVisible = false;
        Review.IsVisible = false;
        Status.IsVisible = false;
        AddedSummary.Text = imported.AddedEntries == 1
            ? "1 diary entry added."
            : $"{imported.AddedEntries:N0} diary entries added.";
        AddedSummary.IsVisible = imported.AddedEntries > 0;
        UpdatedSummary.Text = imported.UpdatedEntries == 1 ? "1 diary entry updated from Windows."
            : $"{imported.UpdatedEntries:N0} diary entries updated from Windows.";
        UpdatedSummary.IsVisible = imported.UpdatedEntries > 0;
        KeptSummary.Text = imported.KeptAndroid == 1 ? "Kept 1 Android diary entry."
            : $"Kept {imported.KeptAndroid:N0} Android diary entries.";
        KeptSummary.IsVisible = imported.KeptAndroid > 0;
        LinkedSummary.Text = $"Linked {imported.LinkedEntries:N0} existing {(imported.LinkedEntries == 1 ? "entry" : "entries")}.";
        LinkedSummary.IsVisible = imported.LinkedEntries > 0;
        SkippedSummary.Text = imported.AlreadyImported == 1 ? "1 diary entry already on Android."
            : $"{imported.AlreadyImported:N0} diary entries already on Android.";
        SkippedSummary.IsVisible = imported.AlreadyImported > 0;
        string[] waterLines =
        [
            imported.WaterUpdated > 0 ? $"Updated water for {imported.WaterUpdated:N0} {(imported.WaterUpdated == 1 ? "day" : "days")}." : "",
            imported.WaterKept > 0 ? $"Kept Android water totals for {imported.WaterKept:N0} {(imported.WaterKept == 1 ? "day" : "days")}." : ""
        ];
        WaterSummary.Text = string.Join("\n", waterLines.Where(line => line.Length > 0));
        WaterSummary.IsVisible = WaterSummary.Text.Length > 0;
        string[] noteLines =
        [
            imported.NotesUpdated > 0 ? $"Updated diary notes for {imported.NotesUpdated:N0} {(imported.NotesUpdated == 1 ? "day" : "days")}." : "",
            imported.NotesKept > 0 ? $"Kept Android diary notes for {imported.NotesKept:N0} {(imported.NotesKept == 1 ? "day" : "days")}." : ""
        ];
        NotesSummary.Text = string.Join("\n", noteLines.Where(line => line.Length > 0));
        NotesSummary.IsVisible = NotesSummary.Text.Length > 0;
        string[] weightLines =
        [
            imported.WeightsUpdated > 0 ? $"Updated weight check-ins for {imported.WeightsUpdated:N0} {(imported.WeightsUpdated == 1 ? "day" : "days")}." : "",
            imported.WeightsKept > 0 ? $"Kept Android weight check-ins for {imported.WeightsKept:N0} {(imported.WeightsKept == 1 ? "day" : "days")}." : ""
        ];
        WeightsSummary.Text = string.Join("\n", weightLines.Where(line => line.Length > 0));
        WeightsSummary.IsVisible = WeightsSummary.Text.Length > 0;
        string[] activityLines =
        [
            imported.ActivitiesUpdated > 0 ? $"Updated {imported.ActivitiesUpdated:N0} {(imported.ActivitiesUpdated == 1 ? "activity" : "activities")}." : "",
            imported.ActivitiesKept > 0 ? $"Kept {imported.ActivitiesKept:N0} Android {(imported.ActivitiesKept == 1 ? "activity choice" : "activity choices")}." : ""
        ];
        ActivitiesSummary.Text = string.Join("\n", activityLines.Where(line => line.Length > 0));
        ActivitiesSummary.IsVisible = ActivitiesSummary.Text.Length > 0;
        string[] targetLines =
        [
            imported.TargetsUpdated > 0 ? $"Updated {imported.TargetsUpdated:N0} daily {(imported.TargetsUpdated == 1 ? "target" : "targets")}." : "",
            imported.TargetsKept > 0 ? $"Kept {imported.TargetsKept:N0} Android {(imported.TargetsKept == 1 ? "target" : "targets")}." : ""
        ];
        DailyTargetsSummary.Text = string.Join("\n", targetLines.Where(line => line.Length > 0));
        DailyTargetsSummary.IsVisible = DailyTargetsSummary.Text.Length > 0;
        CustomFoodsSummary.Text = imported.CustomFoods.Summary;
        CustomFoodsSummary.IsVisible = CustomFoodsSummary.Text.Length > 0;
        SavedMealsSummary.Text = imported.SavedMeals.Summary;
        SavedMealsSummary.IsVisible = SavedMealsSummary.Text.Length > 0;
        CalendarSummary.Text = imported.Calendar.Summary;
        CalendarSummary.IsVisible = CalendarSummary.Text.Length > 0;
        MealDraftsSummary.Text = imported.MealDrafts.Summary;
        MealDraftsSummary.IsVisible = MealDraftsSummary.Text.Length > 0;
        string[] healthLines =
        [
            HealthLine(imported.Labs, "lab result", "lab results"),
            HealthLine(imported.MedicationNotes, "medication note", "medication notes"),
            HealthLine(imported.Documents, "document", "documents")
        ];
        HealthSummary.Text = string.Join("\n", healthLines.Where(line => line.Length > 0));
        HealthSummary.IsVisible = HealthSummary.Text.Length > 0;
        TargetsSummary.IsVisible = imported.AppliedTargets;
        Result.IsVisible = true;
        ContinueButton.Text = sharedDocument is not null ? "Back to shared folder" : imported.LatestDiaryDay is DateOnly day
            ? $"View {day:MMM d} diary"
            : "Back to diary";
        SemanticScreenReader.Default.Announce(Heading.Text);
    }

    private static string HealthLine(ImportCounts counts, string singular, string plural) => counts.Total == 0 ? ""
        : $"{counts.Added:N0} {(counts.Added == 1 ? singular : plural)} added"
          + (counts.Skipped > 0 ? $" · {counts.Skipped:N0} already imported" : "");

    private void SetBusy(bool value)
    {
        busy = value;
        ChooseButton.IsEnabled = !value;
        UnlockSection.IsEnabled = !value;
        Review.IsEnabled = !value;
        Activity.IsVisible = value;
        Activity.IsRunning = value;
        NavigationPage.SetHasBackButton(this, !value);
        UpdateAction();
    }

    private void ShowStatus(string message)
    {
        Status.Text = message;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
