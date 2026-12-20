using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal partial class AndroidDiaryImportWindow : Window
{
    private readonly AndroidDiaryImport importer;
    private readonly string path;
    private readonly bool encrypted;
    private readonly EncryptedDiaryFile.LockedDiary? sharedFile;
    private AndroidDiaryFile? file;
    private ReviewItem[] items = [];
    private IReadOnlyDictionary<Guid, AndroidDiaryChoice>? choices;
    private WaterDiaryChange[] water = [];
    private IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? waterChoices;
    private DiaryNoteChange[] notes = [];
    private IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? noteChoices;
    private WeightDiaryChange[] weights = [];
    private IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? weightChoices;
    private ActivityDiaryChange[] activities = [];
    private IReadOnlyDictionary<Guid, ActivityDiaryChoice>? activityChoices;
    private TargetDiaryChange[] targets = [];
    private IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>? targetChoices;
    private CustomFoodChange[] customFoods = [];
    private IReadOnlyDictionary<Guid, CustomFoodChoice>? customFoodChoices;
    private SavedMealChange[] savedMeals = [];
    private IReadOnlyDictionary<Guid, SavedMealChoice>? savedMealChoices;
    private CalendarDifference[] calendar = [];
    private IReadOnlyList<CalendarChoice>? calendarChoices;
    private MealDraftChange[] mealDrafts = [];
    private IReadOnlyDictionary<DateOnly, MealDraftChoice>? mealDraftChoices;
    private bool busy;

    internal AndroidDiaryImportResult Result { get; private set; }

    internal AndroidDiaryImportWindow(Window owner, AndroidDiaryImport importer, string path, bool encrypted = false,
        EncryptedDiaryFile.LockedDiary? sharedFile = null)
    {
        this.importer = importer;
        this.path = path;
        this.encrypted = encrypted;
        this.sharedFile = sharedFile;
        InitializeComponent();
        Owner = owner;
        if (encrypted)
        {
            Title = "CalorieContext — Import encrypted diary";
            Heading.Text = "Import encrypted diary";
            Review.Visibility = Visibility.Collapsed;
            UnlockPanel.Visibility = Visibility.Visible;
            Passphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
        }
        Loaded += LoadPreview;
    }

    private string? SharedFingerprint => sharedFile?.Fingerprint;

    private async void LoadPreview(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadPreview;
        if (encrypted)
            Passphrase.Focus();
        else
            await LoadFile();
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        string passphrase = Passphrase.Password;
        if (!EncryptedDiaryFile.CanUnlock(passphrase))
        {
            Status.Text = "Enter the passphrase for the diary file.";
            Passphrase.Focus();
            return;
        }
        Passphrase.Clear();
        await LoadFile(passphrase);
        if (UnlockPanel.IsVisible) Passphrase.Focus();
    }

    private async Task LoadFile(string? passphrase = null)
    {
        SetBusy(true, encrypted ? "Unlocking diary…" : "Reading the Android diary file…");
        try
        {
            var snapshot = await Task.Run(() =>
            {
                var transfer = passphrase is null ? AndroidDiaryFile.Read(path) : ReadEncrypted(passphrase);
                return (File: transfer, Preview: importer.PreviewTransfer(transfer, SharedFingerprint));
            });
            UnlockPanel.Visibility = Visibility.Collapsed;
            ShowPreview(snapshot.File, snapshot.Preview);
        }
        catch (Exception error) when (IsImportError(error))
        {
            SetBusy(false, error is InvalidDataException ? error.Message : "The diary file could not be opened. Try again.");
        }
    }

    private AndroidDiaryFile ReadEncrypted(string passphrase)
    {
        if (sharedFile is not null)
            return sharedFile.Unlock(DiaryTransferSource.Android, passphrase);
        using var input = File.OpenRead(path);
        return EncryptedDiaryFile.Read(input, DiaryTransferSource.Android, passphrase);
    }

    private void ShowPreview(AndroidDiaryFile snapshot, AndroidDiaryTransferPreview preview)
    {
        var previous = items.ToDictionary(item => item.Food.Id);
        bool includeWater = !ReferenceEquals(file, snapshot) || UseWater.IsChecked == true;
        bool includeNotes = !ReferenceEquals(file, snapshot) || UseNotes.IsChecked == true;
        bool includeWeights = !ReferenceEquals(file, snapshot) || UseWeights.IsChecked == true;
        bool includeActivities = !ReferenceEquals(file, snapshot) || UseActivities.IsChecked == true;
        bool includeDailyTargets = !ReferenceEquals(file, snapshot) || UseDailyTargets.IsChecked == true;
        bool includeCustomFoods = !ReferenceEquals(file, snapshot) || UseCustomFoods.IsChecked == true;
        bool includeSavedMeals = !ReferenceEquals(file, snapshot) || UseSavedMeals.IsChecked == true;
        bool includeCalendar = !ReferenceEquals(file, snapshot) || UseCalendar.IsChecked == true;
        bool includeMealDrafts = !ReferenceEquals(file, snapshot) || UseMealDrafts.IsChecked == true;
        file = snapshot;
        choices = null;
        water = preview.Water;
        waterChoices = null;
        notes = preview.Notes;
        noteChoices = null;
        weights = preview.Weights;
        weightChoices = null;
        activities = preview.Activities;
        activityChoices = null;
        targets = preview.Targets;
        targetChoices = null;
        customFoods = preview.CustomFoods;
        customFoodChoices = null;
        savedMeals = preview.SavedMeals;
        savedMealChoices = null;
        calendar = preview.Calendar;
        calendarChoices = null;
        mealDrafts = preview.MealDrafts;
        mealDraftChoices = null;
        DateRange.Visibility = snapshot.HasDiaryContents || snapshot.Calendar.Any(c => c.Start != null) || snapshot.MealDrafts.Length > 0 || !snapshot.HasContents
            ? Visibility.Visible : Visibility.Collapsed;
        DateRange.Text = new ReportRange(file.Start, file.End).Label;
        items = preview.Foods.Select(row => new ReviewItem(row)
        {
            Include = previous.TryGetValue(row.Food.Id, out var item) && item.Disposition == row.Disposition
                ? item.Include : row.Disposition == AndroidDiaryDisposition.Ready
        }).ToArray();
        Review.ItemsSource = items;
        Review.Visibility = items.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        MatchNote.Visibility = VisibleIf(AndroidDiaryDisposition.PossibleMatch);
        LinkNote.Visibility = VisibleIf(AndroidDiaryDisposition.LinkExisting);
        ChangeNote.Visibility = ReviewButton.Visibility = VisibleIf(AndroidDiaryDisposition.NeedsReview);
        WaterSection.Visibility = snapshot.Water.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WaterActions.Visibility = water.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseWater.IsChecked = water.Length > 0 && includeWater;
        NotesSection.Visibility = snapshot.Notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NotesActions.Visibility = notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseNotes.IsChecked = notes.Length > 0 && includeNotes;
        WeightsSection.Visibility = snapshot.Weights.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        WeightsActions.Visibility = weights.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseWeights.IsChecked = weights.Length > 0 && includeWeights;
        ActivitiesSection.Visibility = snapshot.Activities.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActivitiesActions.Visibility = activities.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseActivities.IsChecked = activities.Length > 0 && includeActivities;
        DailyTargetsSection.Visibility = snapshot.Targets is not null ? Visibility.Visible : Visibility.Collapsed;
        DailyTargetsActions.Visibility = targets.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseDailyTargets.IsChecked = targets.Length > 0 && includeDailyTargets;
        CustomFoodsSection.Visibility = snapshot.CustomFoods.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CustomFoodsActions.Visibility = customFoods.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseCustomFoods.IsChecked = customFoods.Length > 0 && includeCustomFoods;
        SavedMealsSection.Visibility = snapshot.SavedMeals.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SavedMealsActions.Visibility = savedMeals.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseSavedMeals.IsChecked = savedMeals.Length > 0 && includeSavedMeals;
        CalendarSection.Visibility = snapshot.Calendar.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CalendarActions.Visibility = calendar.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseCalendar.IsChecked = calendar.Length > 0 && includeCalendar;
        MealDraftsSection.Visibility = snapshot.MealDrafts.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MealDraftsActions.Visibility = mealDrafts.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UseMealDrafts.IsChecked = mealDrafts.Length > 0 && includeMealDrafts;
        SetBusy(false);
        ShowSelection();

        Visibility VisibleIf(AndroidDiaryDisposition disposition) =>
            items.Any(item => item.Disposition == disposition) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InclusionChanged(object sender, RoutedEventArgs e) => ShowSelection();

    private void Review_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var changes = items.Select(item => item.Change).OfType<AndroidDiaryChange>().ToArray();
        if (changes.Length == 0) return;

        var dialog = new AndroidDiaryReviewWindow(this, changes, choices, (Review.SelectedItem as ReviewItem)?.Food.Id);
        if (dialog.ShowDialog() != true) return;

        choices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewWater_Click(object sender, RoutedEventArgs e)
    {
        if (busy || water.Length == 0)
            return;
        var dialog = new WaterDiaryReviewWindow(this, water, waterChoices);
        if (dialog.ShowDialog() != true)
            return;
        waterChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewNotes_Click(object sender, RoutedEventArgs e)
    {
        if (busy || notes.Length == 0)
            return;
        var dialog = new DiaryNoteReviewWindow(this, notes, noteChoices);
        if (dialog.ShowDialog() != true)
            return;
        noteChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewWeights_Click(object sender, RoutedEventArgs e)
    {
        if (busy || weights.Length == 0)
            return;
        var dialog = new WeightDiaryReviewWindow(this, weights, weightChoices);
        if (dialog.ShowDialog() != true)
            return;
        weightChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewActivities_Click(object sender, RoutedEventArgs e)
    {
        if (busy || activities.Length == 0)
            return;
        var dialog = new ActivityDiaryReviewWindow(this, activities, activityChoices);
        if (dialog.ShowDialog() != true)
            return;
        activityChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewDailyTargets_Click(object sender, RoutedEventArgs e)
    {
        if (busy || targets.Length == 0)
            return;
        var dialog = new TargetDiaryReviewWindow(this, targets, targetChoices);
        if (dialog.ShowDialog() != true)
            return;
        targetChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewCustomFoods_Click(object sender, RoutedEventArgs e)
    {
        if (busy || customFoods.Length == 0) return;
        var dialog = new CustomFoodReviewWindow(this, customFoods, customFoodChoices);
        if (dialog.ShowDialog() != true) return;
        customFoodChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewSavedMeals_Click(object sender, RoutedEventArgs e)
    {
        if (busy || savedMeals.Length == 0) return;
        var dialog = new SavedMealTransferReviewWindow(this, savedMeals, savedMealChoices);
        if (dialog.ShowDialog() != true) return;
        savedMealChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewMealDrafts_Click(object sender, RoutedEventArgs e)
    {
        if (busy || mealDrafts.Length == 0) return;
        var dialog = new MealDraftReviewWindow(this, mealDrafts, mealDraftChoices);
        if (dialog.ShowDialog() != true) return;
        mealDraftChoices = dialog.Choices;
        ShowSelection();
    }

    private void ReviewCalendar_Click(object sender, RoutedEventArgs e)
    {
        if (busy || calendar.Length == 0) return;
        var dialog = new CalendarReviewWindow(this, calendar, calendarChoices);
        if (dialog.ShowDialog() != true) return;
        calendarChoices = dialog.Choices;
        ShowSelection();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (busy || file is not { } snapshot)
            return;
        var selection = items.Where(item => item.CanInclude && item.Include).Select(item => item.Food.Id).ToHashSet();
        var decisions = choices;
        var waterDecisions = waterChoices;
        bool includeWater = IncludeWater;
        var noteDecisions = noteChoices;
        bool includeNotes = IncludeNotes;
        var weightDecisions = IncludeWeights ? weightChoices : null;
        var activityDecisions = IncludeActivities ? activityChoices : null;
        var targetDecisions = IncludeDailyTargets ? targetChoices : null;
        var customFoodDecisions = IncludeCustomFoods ? customFoodChoices : null;
        var savedMealDecisions = IncludeSavedMeals ? savedMealChoices : null;
        var calendarDecisions = IncludeCalendar ? calendarChoices : null;
        var mealDraftDecisions = IncludeMealDrafts ? mealDraftChoices : null;
        if (!CanApply(selection.Count))
            return;

        SetBusy(true, mealDraftDecisions is not null ? "Applying draft choices…" :
            savedMealDecisions is not null ? "Applying saved meal choices…" : customFoodDecisions is not null ? "Applying custom food choices…" :
            includeWater || includeNotes || weightDecisions is not null || activityDecisions is not null || targetDecisions is not null
                ? "Applying diary choices…" : "Importing food entries…");
        try
        {
            Result = await Task.Run(() => importer.Apply(snapshot, selection, decisions, SharedFingerprint,
                includeWater, waterDecisions, includeNotes, noteDecisions, weightDecisions, activityDecisions, targetDecisions,
                customFoodDecisions, savedMealDecisions, mealDraftDecisions, calendarDecisions));
            SetBusy(false);
            DialogResult = true;
        }
        catch (AndroidDiaryReviewRequiredException)
        {
            try
            {
                var updated = await Task.Run(() => importer.PreviewTransfer(snapshot, SharedFingerprint));
                ShowPreview(snapshot, updated);
                Status.Text = "Local records changed. Review the refreshed preview before applying your choices.";
            }
            catch (Exception error) when (IsImportError(error))
            {
                file = null;
                SetBusy(false, "The Windows diary could not be compared. Reopen the Android file to try again.");
            }
        }
        catch (Exception error) when (IsImportError(error))
        {
            SetBusy(false, "The import could not be completed. Your diary is unchanged. Try again.");
        }
    }

    private void SetBusy(bool value, string? message = null)
    {
        busy = value;
        CloseButton.IsEnabled = Review.IsEnabled = !value;
        UnlockPanel.IsEnabled = !value;
        ReviewButton.IsEnabled = !value && file is not null;
        WaterActions.IsEnabled = !value;
        NotesActions.IsEnabled = !value;
        WeightsActions.IsEnabled = !value;
        ActivitiesActions.IsEnabled = !value;
        DailyTargetsActions.IsEnabled = !value;
        CustomFoodsActions.IsEnabled = !value;
        SavedMealsActions.IsEnabled = !value;
        CalendarActions.IsEnabled = !value;
        MealDraftsActions.IsEnabled = !value;
        ImportButton.IsEnabled = CanApply(items.Count(item => item.CanInclude && item.Include));
        Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (message is not null)
            Status.Text = message;
    }

    private bool IncludeWater => water.Length > 0 && UseWater.IsChecked == true;
    private bool IncludeNotes => notes.Length > 0 && UseNotes.IsChecked == true;
    private bool IncludeWeights => weights.Length > 0 && UseWeights.IsChecked == true;
    private bool IncludeActivities => activities.Length > 0 && UseActivities.IsChecked == true;
    private bool IncludeDailyTargets => targets.Length > 0 && UseDailyTargets.IsChecked == true;
    private bool IncludeCustomFoods => customFoods.Length > 0 && UseCustomFoods.IsChecked == true;
    private bool IncludeSavedMeals => savedMeals.Length > 0 && UseSavedMeals.IsChecked == true;
    private bool IncludeCalendar => calendar.Length > 0 && UseCalendar.IsChecked == true;
    private bool IncludeMealDrafts => mealDrafts.Length > 0 && UseMealDrafts.IsChecked == true;

    private bool CanApply(int selected) => !busy && file is not null &&
        (selected > 0 || choices is { Count: > 0 } || IncludeWater || IncludeNotes || IncludeWeights || IncludeActivities || IncludeDailyTargets ||
            IncludeCustomFoods || IncludeSavedMeals || IncludeMealDrafts || IncludeCalendar) &&
        (!IncludeCalendar || calendarChoices != null) &&
        (!IncludeWater || waterChoices is not null) && (!IncludeNotes || noteChoices is not null) &&
        (!IncludeWeights || weightChoices is not null) &&
        (!IncludeActivities || activityChoices is not null) &&
        (!IncludeDailyTargets || targetChoices is not null) &&
        (!IncludeCustomFoods || customFoodChoices is not null) &&
        (!IncludeSavedMeals || savedMealChoices is not null) &&
        (!IncludeMealDrafts || mealDraftChoices is not null) &&
        (choices is not null || items.All(item => item.Change is null));

    private void ShowSelection()
    {
        int selected = items.Count(item => item.CanInclude && item.Include);
        int existing = items.Count(item => item.Disposition == AndroidDiaryDisposition.AlreadyInWindows);
        int possible = items.Count(item => item.Disposition == AndroidDiaryDisposition.PossibleMatch);
        int linkable = items.Count(item => item.Disposition == AndroidDiaryDisposition.LinkExisting);
        int reviewed = items.Count(item => item.Disposition == AndroidDiaryDisposition.Reviewed);
        int changes = items.Count(item => item.Change is not null);
        int selectedLinks = items.Count(item => item.Disposition == AndroidDiaryDisposition.LinkExisting && item.Include);
        Status.Text = items.Length == 0 ? file is { Targets: null, CustomFoods.Length: 0, SavedMeals.Length: 0, MealDrafts.Length: 0, Calendar.Length: 0 }
            ? "This file contains no food entries." : ""
            : $"{selected:N0} selected • {existing:N0} already in Windows • {possible:N0} possible {(possible == 1 ? "match" : "matches")}" +
                (linkable > 0 ? $" • {linkable:N0} can link" : "") + (reviewed > 0 ? $" • {reviewed:N0} already reviewed" : "") +
                (changes > 0 ? choices is null ? $" • {changes:N0} to review" : $" • {changes:N0} choices ready" : "");
        WaterNote.Text = water.Length == 0 ? "The water totals match your diary."
            : waterChoices is null ? $"{water.Length:N0} water {(water.Length == 1 ? "day" : "days")} to review"
            : $"{waterChoices.Values.Count(choice => choice.UseIncoming):N0} use Android · {waterChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        NotesStatus.Text = notes.Length == 0 ? "The notes match your diary."
            : noteChoices is null ? $"{notes.Length:N0} diary {(notes.Length == 1 ? "note" : "notes")} to review"
            : $"{noteChoices.Values.Count(choice => choice.UseIncoming):N0} use Android · {noteChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        WeightsStatus.Text = weights.Length == 0 ? "The weight check-ins match your diary."
            : weightChoices is null ? $"{weights.Length:N0} weight {(weights.Length == 1 ? "check-in" : "check-ins")} to review"
            : $"{weightChoices.Values.Count(choice => choice.UseIncoming):N0} use Android · {weightChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        ActivitiesStatus.Text = activities.Length == 0 ? "The activities match your diary."
            : activityChoices is null ? $"{activities.Length:N0} {(activities.Length == 1 ? "activity" : "activities")} to review"
            : $"{activityChoices.Values.Count(choice => choice.UseIncoming):N0} use Android · {activityChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        DailyTargetsStatus.Text = targets.Length == 0 ? "The daily targets match your settings."
            : targetChoices is null ? $"{targets.Length:N0} daily {(targets.Length == 1 ? "target" : "targets")} to review"
            : $"{targetChoices.Values.Count(choice => choice.UseIncoming):N0} change · {targetChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Windows";
        CustomFoodsStatus.Text = customFoods.Length == 0 ? "These custom foods are up to date."
            : customFoodChoices is null ? $"{customFoods.Length:N0} custom {(customFoods.Length == 1 ? "food" : "foods")} to review"
            : $"{customFoodChoices.Count:N0} {(customFoodChoices.Count == 1 ? "choice" : "choices")} ready";
        SavedMealsStatus.Text = savedMeals.Length == 0 ? "These saved meals are up to date."
            : savedMealChoices is null ? $"{savedMeals.Length:N0} saved {(savedMeals.Length == 1 ? "meal" : "meals")} to review"
            : $"{savedMealChoices.Count:N0} {(savedMealChoices.Count == 1 ? "choice" : "choices")} ready";
        CalendarStatus.Text = "Target calendar · " + CalendarReviewRow.Counts(calendar.Length, calendarChoices);
        MealDraftsStatus.Text = mealDrafts.Length == 0 ? "These Meal Planner drafts are up to date."
            : mealDraftChoices is null ? $"{mealDrafts.Length:N0} {(mealDrafts.Length == 1 ? "date" : "dates")} to review"
            : $"{mealDraftChoices.Count:N0} {(mealDraftChoices.Count == 1 ? "choice" : "choices")} ready";
        bool onlyLibrary = selected == 0 && changes == 0 && !IncludeWater && !IncludeNotes && !IncludeWeights && !IncludeActivities && !IncludeDailyTargets;
        ImportButton.Content = IncludeCalendar ? "_Apply selected" : IncludeMealDrafts ? onlyLibrary && !IncludeCustomFoods && !IncludeSavedMeals ? "_Apply draft choices" : "_Apply selected"
            : IncludeSavedMeals ? onlyLibrary && !IncludeCustomFoods ? "_Apply meal choices" : "_Apply selected"
            : IncludeCustomFoods ? onlyLibrary
            ? "_Apply food choices" : "_Apply selected"
            : IncludeDailyTargets ? selected == 0 && changes == 0 && !IncludeWater && !IncludeNotes && !IncludeWeights && !IncludeActivities
            ? "_Apply target choices" : "_Apply selected"
            : IncludeActivities ? selected == 0 && changes == 0 && !IncludeWater && !IncludeNotes && !IncludeWeights
            ? "_Apply activity choices" : "_Apply selected"
            : IncludeWeights ? selected == 0 && changes == 0 && !IncludeWater && !IncludeNotes
            ? "_Apply weight choices" : "_Apply selected"
            : IncludeNotes ? selected == 0 && changes == 0 && !IncludeWater ? "_Apply note choices" : "_Apply selected"
            : IncludeWater ? selected == 0 && changes == 0 ? "_Apply water choices" : "_Apply selected"
            : changes > 0 ? selected == 0 ? "_Apply diary choices" : "_Apply selected"
            : selected > 0 && selected == selectedLinks ? "_Link selected"
            : selectedLinks > 0 ? "_Apply selected" : "_Import selected";
        ImportButton.IsEnabled = CanApply(selected);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (busy) e.Cancel = true;
        if (!e.Cancel) Passphrase.Clear();
    }

    private static bool IsImportError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or SqliteException or FormatException or CryptographicException or PlatformNotSupportedException;

    internal static string FormatPortion(string serving, double quantity) => serving == "g" ? $"{quantity:0.####} g"
        : quantity == 1 ? serving : $"{quantity:0.####} × {serving}";

    private sealed class ReviewItem(AndroidDiaryPreviewRow row)
    {
        internal AndroidDiaryFood Food => row.Food;
        internal AndroidDiaryDisposition Disposition => row.Disposition;
        internal AndroidDiaryChange? Change => row.Change;
        public bool CanInclude => row.CanInclude;
        public bool Include { get; set; }
        public string IncludeLabel => $"{(Disposition == AndroidDiaryDisposition.LinkExisting ? "Link" : "Include")} {Food.Name} on {Date} for {Meal}";
        public string Date => Food.Day.ToString("d");
        public string Meal => Food.Meal;
        public string Name => Food.Name;
        public string Portion => FormatPortion(Food.Serving, Food.Quantity);
        public string Calories => Food.Nutrition.Calories?.ToString("0.##") ?? "—";
        public string Status => Disposition switch
        {
            AndroidDiaryDisposition.AlreadyInWindows => "Already in Windows",
            AndroidDiaryDisposition.PossibleMatch => "Possible match",
            AndroidDiaryDisposition.LinkExisting => "Link existing",
            AndroidDiaryDisposition.NeedsReview => "Review change",
            AndroidDiaryDisposition.Reviewed => "Already reviewed",
            _ => "Ready"
        };
    }
}
