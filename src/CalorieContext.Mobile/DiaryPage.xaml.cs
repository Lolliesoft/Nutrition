using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DailyNavigation mainNavigation;
    private readonly ConnectedPanel activity;
    private readonly ConnectedPanel workouts;
    private bool connectedReady;
    private readonly SharedDiaryUpdateCheck sharedDiaryCheck;
    private SharedDiaryNotice sharedDiaryNotice;
    private bool opening;
    private int refreshVersion;
    private readonly SemaphoreSlim overviewReads = new(1, 1);
    private DateOnly day;
    private DateOnly? displayedDay;
    private (DateOnly Day, DateOnly Today, Task<DailyOverview> Read)? startup;
    private MealLogUndo? displayedUndo;
    private DiaryStreak? displayedStreak;
    private string? displayedNote;
    private readonly HashSet<string> expandedMeals = new(StringComparer.OrdinalIgnoreCase);
    private DateOnly? expandedDay;
    private bool medicationsExpanded;
    private bool showNutrients;

    internal DiaryPage(DiaryStore diary, FoodCatalog catalog, DailyNavigation mainNavigation, bool launching)
    {
        // Overlap the first SQLite read with building the dashboard views. Welcome
        // and restore flows must finish before reading or creating a diary.
        if (launching)
        {
            var selected = mainNavigation.Day;
            var today = DailyNavigation.Today;
            startup = (selected, today, Task.Run(() => diary.ReadDailyOverview(selected, today)));
        }
        InitializeComponent();
        this.diary = diary;
        this.catalog = catalog;
        this.mainNavigation = mainNavigation;
        activity = new(this, null, ClearActivity, LoadActivityAsync);
        workouts = new(this, null, ClearWorkouts, DiscoverWorkoutsAsync);
        sharedDiaryCheck = new(token => AndroidSharedDiaryFolder.CheckForUpdates(diary, token), ShowSharedDiaryNotice);
        Progress.ProfileRequested += ProfileClicked;
        Progress.WaterRequested += WaterAdjustmentClicked;
        Progress.WaterGoalRequested += WaterGoalClicked;
        Progress.WaterStepRequested += WaterStepClicked;
        Progress.NutrientsRequested += NutrientsClicked;
        Progress.InspectNutrient += InspectNutrient;
        Progress.NutritionModeChanged += NutritionModeChanged;
        Progress.ReviewChanged += ReviewChanged;
        FastingTimer.RunningRequested += FastingRunningRequested;
        ShowDate(mainNavigation.Day, DailyNavigation.Today);
    }

    private bool onScreen;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        onScreen = true;
        UpdateAccessCountdown();
        if (Window is { } window) window.Resumed += ResumeDashboard;
        await RefreshSelectedDayAsync();
        if (onScreen) RefreshSharedDiaryNotice();
    }

    protected override void OnDisappearing()
    {
        onScreen = false;
        MovementAwards.Close(this);
        if (Window is { } window) window.Resumed -= ResumeDashboard;
        refreshVersion++;
        DismissStreakCelebration();
        CloseSummary();
        ClearWaterUndo();
        CancelSharedDiaryCheck();
        FastingTimer.Pause();
        base.OnDisappearing();
    }

    internal void RefreshSharedDiaryNotice()
    {
        if (PremiumAccess.Allows(PremiumFeature.Transfer)) _ = sharedDiaryCheck.RefreshAsync();
        else SharedDiaryNoticeButton.IsVisible = false;
    }

    internal void UpdateAccessCountdown()
    {
        var status = PremiumAccess.Current;
        AccessCountdown.IsVisible = status.Countdown;
        if (!status.Countdown || status.NextChange is not { } change) return;
        string time = status.DaysLeft == 1 ? "Last day" : $"{status.DaysLeft} days left";
        AccessCountdown.Text = $"{change.Title} · {time}\u00a0›";
    }

    private async void AccessCountdownClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new PremiumPage());

    private async void ResumeDashboard(object? sender, EventArgs e)
    {
        UpdateAccessCountdown();
        HeaderResized(DashboardHeader, e);
        DateBarResized(DateBar, e);
        ArrangeTools();
        LinkBarResized(LinkBar, e);
        await RefreshSelectedDayAsync();
    }

    private async void ThemesClicked(object? sender, EventArgs e)
    {
        if (Application.Current is App app)
            await OpenDiaryPageAsync(() => new ThemesPage(app));
    }

    private void HeaderResized(object? sender, EventArgs e)
    {
        if (sender is not Grid { Width: > 0 } header || EditCaption is null || BrandName is null) return;
        var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
        var layout = DashboardSettings.HeaderPresentation(header.Width, scale);
        EditCaption.IsVisible = layout.ShowEditCaption;
        BrandName.FontSize = DashboardSettings.ActionTextSize(header.Width - 184 - (layout.ShowEditCaption ? 30 : 0),
            scale, layout.BrandSize, 7.2);
    }

    private async void EditDashboardClicked(object? sender, EventArgs e)
    {
        await displayWrite;
        displayReset = true;
        await OpenDiaryPageAsync(() => new DashboardSettingsPage(diary, display));
    }

    internal void CancelSharedDiaryCheck() => sharedDiaryCheck.Cancel();

    private void ShowSharedDiaryNotice(SharedDiaryCheckResult result)
    {
        var notice = PremiumAccess.Allows(PremiumFeature.Transfer) ? result.Notice : SharedDiaryNotice.None;
        sharedDiaryNotice = notice;
        SharedDiaryNoticeButton.IsVisible = notice != SharedDiaryNotice.None;
        SharedDiaryNoticeButton.Text = notice == SharedDiaryNotice.UpdateAvailable
            ? SharedDiaryUpdateCheck.PendingLabel(result.PendingCount) : SharedDiaryUpdateCheck.ReconnectLabel;
        SemanticProperties.SetHint(SharedDiaryNoticeButton, notice == SharedDiaryNotice.UpdateAvailable
            ? "Open the shared diary inbox" : SharedDiaryUpdateCheck.FolderUnavailable);
    }

    private async void SharedDiaryNoticeClicked(object? sender, EventArgs e)
    {
        if (opening || sharedDiaryNotice == SharedDiaryNotice.None || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;
        opening = true;
        var notice = sharedDiaryNotice;
        ShowSharedDiaryNotice(default);
        try
        {
            var page = new SharedDiaryFolderPage(diary, day, mainNavigation.SelectDay, notice);
            await Navigation.PushAsync(page);
            await page.OpenNoticeAsync();
        }
        finally { opening = false; }
    }

    private int newWorkouts;
    private bool moreWorkouts;

    private void UpdateWorkoutBadge()
    {
        if (workoutBadge == null || workoutCount == null || workoutButton == null) return;
        workoutBadge.IsVisible = newWorkouts > 0;
        workoutCount.Text = Math.Min(99, newWorkouts).ToString() + (newWorkouts > 99 || moreWorkouts ? "+" : "");
        SemanticProperties.SetDescription(workoutButton, newWorkouts > 0
            ? $"Workouts, {newWorkouts} new in the last seven days" : "Workouts");
    }

    private void ClearWorkouts()
    {
        newWorkouts = 0;
        moreWorkouts = false;
        UpdateWorkoutBadge();
    }

    private async Task DiscoverWorkoutsAsync(CancellationToken token)
    {
        if (!PremiumAccess.Allows(PremiumFeature.Health)) return;
        var connection = mainNavigation.Connection;
        if (!connection.DiscoverWorkouts || !connection.Provider.CanReadWorkouts) return;
        var today = DailyNavigation.Today;
        var source = connection.SourceId;
        var zone = TimeZoneInfo.Local;
        var window = WorkoutReview.Window(today, 7, today, zone);
        try
        {
            var batch = await connection.Provider.ReadWorkoutsAsync(window, token);
            var sessions = batch.Completed(window, DateTimeOffset.Now, source);
            var count = await Task.Run(() => WorkoutReview.DistinctNew(WorkoutReview.Review(sessions, diary, zone)).Count(), token);
            if (token.IsCancellationRequested || !PremiumAccess.Allows(PremiumFeature.Health) ||
                !connection.Provider.CanReadWorkouts || source != connection.SourceId ||
                !connection.AutoRefresh || !connection.DiscoverWorkouts || count == 0) return;
            newWorkouts = count;
            moreWorkouts = batch.Incomplete;
            UpdateWorkoutBadge();
        }
        catch (TimeoutException) { ClearWorkouts(); }
    }

    private DailyActivity? dailyActivity;
    private DiaryProgress consumed;
    private (DateOnly Date, HealthRead Reading)? connectedEnergy;
    private ActivityBalance? balance;

    private void UpdateActivityBalance()
    {
        var active = connectedEnergy is { } live && live.Date == day ? live.Reading : null;
        balance = dailyActivity?.Day == day ? dailyActivity.Balance(consumed, DailyNavigation.Today, active) : null;
        Progress.SetExtra(balance?.Credit);
        EnergyPanel.IsVisible = !display.HideActivity && balance is { Visible: true };
        ActivitySection.IsVisible = EnergyPanel.IsVisible || ConnectedActivity.IsVisible;
        if (!EnergyPanel.IsVisible || balance == null) return;
        EnergyOrigin.Text = balance.Source + " · kcal";
        ActiveBurn.Text = $"Active  {balance.ActiveText}";
        NetFood.Text = $"Net  {balance.NetText}";
        AdjustmentNote.Text = balance.Issue ?? balance.Status;
        SemanticProperties.SetDescription(EnergyDetails, $"{EnergyOrigin.Text}. {ActiveBurn.Text}. {NetFood.Text}. {AdjustmentNote.Text}");
    }

    private void ClearActivity()
    {
        ConnectedActivity.IsVisible = false;
        ActivityOrigin.Text = "";
        DashboardReadings.Clear();
        DashboardReadings.RowDefinitions.Clear();
        DashboardReadings.ColumnDefinitions.Clear();
        connectedEnergy = null;
        UpdateActivityBalance();
        SemanticProperties.SetDescription(ActivityDetails, "Open Health Connect");
    }

    private async Task LoadActivityAsync(CancellationToken token)
    {
        if (!PremiumAccess.Allows(PremiumFeature.Health)) return;
        var connection = mainNavigation.Connection;
        var selected = mainNavigation.Day;
        var plan = connection.Plan;
        var configuration = display;
        if (!HealthConnectSummary.InRange(selected, DailyNavigation.Today)) return;
        var requested = configuration.HideActivity ? Array.Empty<HealthMeasure>() : configuration.Watch
            .Where(m => connection.Provider.Allowed(ConnectedOverview.Info(m))).ToArray();
        var (goals, unit) = await Task.Run(() => (diary.ReadActivityGoals(selected), requested.Contains(HealthMeasure.Weight)
            ? diary.ReadBodyProfile().Unit : WeightUnit.Kilograms), token);
        bool detailed = configuration.WatchStyle == DashboardWatchStyle.Detailed;
        var tiles = requested.Length == 0 ? Array.Empty<ConnectedTile>() :
            await ConnectedOverview.ReadAsync(selected, DateTimeOffset.Now, TimeZoneInfo.Local, plan.Default,
                requested, connection.Provider, token, detailed, detailed, plan);
        var active = tiles.FirstOrDefault(t => t.Reading.Info.Metric == HealthMeasure.ActiveEnergy)?.Reading;
        if (active == null && goals.Allowance is { UseSavedWorkouts: false } &&
            selected == DailyNavigation.Today && connection.Provider.Allowed(ConnectedOverview.Info(HealthMeasure.ActiveEnergy)))
            active = (await connection.ReadAsync(selected, [ConnectedOverview.Info(HealthMeasure.ActiveEnergy)], token)).FirstOrDefault();
        if (token.IsCancellationRequested || !PremiumAccess.Allows(PremiumFeature.Health) ||
            selected != mainNavigation.Day || plan != connection.Plan || !connection.Provider.Available) return;
        if (active != null && connection.Provider.Allowed(active.Info))
        {
            connectedEnergy = (selected, active);
            UpdateActivityBalance();
        }
        tiles = tiles.Where(t => connection.Provider.Allowed(t.Reading.Info)).ToArray();
        if (tiles.Length == 0 || !tiles.Any(t => t.Reading.Value != null || t.Days.Any(d => d.Reading?.Value != null))) return;
        // Preserve the configured order after filtering measurements without access.
        var origin = connection.Label(tiles.Select(t => t.Reading.Info));
        ActivityOrigin.Text = detailed ? $"{origin} · 7 days · Change vs {selected.AddDays(-1):MMM d}" : $"{origin} · Checked {DateTime.Now:t}";
        var details = new List<string> { ActivityOrigin.Text };
        bool compact = configuration.WatchStyle == DashboardWatchStyle.Compact;
        int columns = compact ? tiles.Length : Math.Min(2, tiles.Length);
        for (int i = 0; i < columns; i++) DashboardReadings.ColumnDefinitions.Add(new(GridLength.Star));
        for (int i = 0; i < tiles.Length; i++)
        {
            if (i % columns == 0) DashboardReadings.RowDefinitions.Add(new(GridLength.Auto));
            var tile = tiles[i];
            View view = detailed
                ? WatchCard.Create(tile, unit, selected, goals, true, true, dashboard: true)
                : WatchCard.Summary(tile, unit, goals, compact);
            details.Add(SemanticProperties.GetDescription(view));
            DashboardReadings.Add(view, i % columns, i / columns);
            if (i == tiles.Length - 1 && i % columns == 0) Grid.SetColumnSpan(view, columns);
        }
        SemanticProperties.SetDescription(ActivityDetails, string.Join(". ", details));
        ActivitySection.IsVisible = ConnectedActivity.IsVisible = true;
        await MovementAwards.CheckAsync(this, diary, selected, tiles.Select(t => t.Reading),
            () => CanCelebrate(selected) && !token.IsCancellationRequested && plan == connection.Plan &&
                connection.Provider.Available, goals, dailyActivity?.Saved);
    }

    private bool CanCelebrate(DateOnly selected) => onScreen && !opening && selected == displayedDay &&
        selected == mainNavigation.Day && !IsWalkthroughActive && !ShowingStreakCelebration &&
        summarySheet == null && !WaterUndoPanel.IsVisible && !FoodUndoPanel.IsVisible && !UndoPanel.IsVisible &&
        !TargetNoticePanel.IsVisible;

    private async void DashboardWorkoutsClicked(object? sender, EventArgs e) =>
        await ShowSummaryAsync(workouts: true);

    private async void ActivityDetailsClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new HealthConnectPage(diary, day, mainNavigation.Connection), PremiumFeature.Health);

    private async void RetryDayClicked(object? sender, EventArgs e)
    {
        if (RetryDay.IsVisible && !opening) await RefreshSelectedDayAsync();
    }

    private void ShowDayNotice(string message, bool retry)
    {
        // Hide the previous day as one unit. Clearing its grouped list and then
        // immediately replacing it causes two full adapter rebuilds on Android.
        displayedDay = null;
        Meals.IsVisible = false;
        DismissStreakCelebration();
        ClearWaterUndo();
        NotesButton.IsEnabled = NoteDot.IsVisible = StreakChip.IsVisible = false;
        SwapMessage.IsVisible = FoodUndoPanel.IsVisible = ResumeScans.IsVisible = false;
        FastingTimer.Pause();
        WaterTool.Show(null);
        DayMessage.Text = message;
        RetryDay.IsVisible = retry;
        DayNotice.IsVisible = true;
        if (retry) SemanticScreenReader.Default.Announce(message + " Try again.");
    }

    internal async Task RefreshSelectedDayAsync()
    {
        var selected = mainNavigation.Day;
        var today = DailyNavigation.Today;
        if (day != selected) activity.Refresh();
        ShowDate(selected, today);
        int request = ++refreshVersion;
        var initial = startup;
        startup = null;
        var read = initial is { } first && first.Day == selected && first.Today == today ? first.Read : null;
        if (displayedDay != selected && read?.IsCompletedSuccessfully != true)
            ShowDayNotice($"Loading {selected:MMM d}…", retry: false);

        DailyOverview? summary = null;
        string? status = null;
        try
        {
            await displayWrite;
            // A resume, date change and navigation return can arrive together.
            // Let a running SQLite read finish, then skip any superseded requests.
            await overviewReads.WaitAsync();
            try
            {
                if (request != refreshVersion && read == null) return;
                summary = await (read ?? Task.Run(() => diary.ReadDailyOverview(selected, today)));
            }
            finally { overviewReads.Release(); }
            if (summary.Food.Calories.Logged.EntryCount == 0 && summary.Projection is null)
                status = "No foods logged for this day.";
        }
        catch (InvalidDataException error)
        {
            status = error.Message;
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            status = $"Couldn’t load your diary for {selected:D}.";
        }

        if (request != refreshVersion)
            return;

        if (summary == null)
        {
            ShowDayNotice(status ?? "Couldn’t open this day.", retry: true);
            return;
        }
        DayNotice.IsVisible = false;
        displayedDay = selected;
        FoodUndoPanel.IsVisible = selected == undoSource && foodUndo != null;
        ShowDiary(summary, status);
        Meals.IsVisible = true;
        if (initial.HasValue && Platform.CurrentActivity is MainActivity host) host.ReportDashboardDrawn();
        if (!IsWalkthroughActive) TryShowStreakCelebration();
        CheckWalkthrough();
        if (!connectedReady)
        {
            Dispatcher.Dispatch(() =>
            {
                if (connectedReady || request != refreshVersion) return;
                connectedReady = true;
                activity.Activate(mainNavigation.Connection);
                workouts.Activate(mainNavigation.Connection);
            });
        }
        if (summary.Dashboard.KitchenCard) await ShowKitchenAsync(selected, today, request);
        if (selected == today && summary.Activity is { } activityDay && CelebrationSettingsPage.Activity &&
            (activityDay.Goals.Weekly != null || (activityDay.Goals.ActiveKcal != null && activityDay.Saved.Energy.Sessions > 0)))
        {
            var energy = connectedEnergy is { } live && live.Date == selected ? live.Reading : null;
            await MovementAwards.CheckAsync(this, diary, selected, energy == null ? [] : [energy],
                () => request == refreshVersion && CanCelebrate(selected), activityDay.Goals, activityDay.Saved, summary.FirstName);
        }
    }

    private ScanReminder[] scanReminders = [];

    private async void ResumeScansClicked(object? sender, EventArgs e)
    {
        var reminders = scanReminders;
        if (opening || reminders.Length == 0) return;
        var selected = reminders[0];
        if (reminders.Length > 1)
        {
            string? choice = await DisplayActionSheetAsync("Resume meal", "Cancel", null,
                reminders.Select(item => item.Description).ToArray());
            selected = reminders.FirstOrDefault(item => item.Description == choice);
            if (selected == null) return;
        }
        opening = true;
        try { await ScanMealPage.OpenAsync(this, diary, catalog, selected.Day, selected.Meal, selected.Destination, resume: true); }
        finally { opening = false; }
    }

    private async void OpenCalendarTargets(object? sender, EventArgs args) =>
        await mainNavigation.OpenTargetCalendarAsync(this);

    private async void OpenWeeklyBudget(object? sender, EventArgs args)
    {
        if (BudgetShortcut.BindingContext is WeeklyBalance current)
            await OpenDiaryPageAsync(() => new TargetBudgetPage(diary, current.Period, mainNavigation), PremiumFeature.Progress);
    }

    private void ShowDiary(DailyOverview summary, string? status)
    {
        scanReminders = summary.ScanReminders;
        SwapMessage.Show(diary, undo => undo.After.Day == day
            && summary.Food.Meals.Any(m => undo.Matches(EntryDestination.Diary, m) ||
                undo.Matches(EntryDestination.Draft, m.Draft)), RefreshSelectedDayAsync);
        ResumeScans.IsVisible = scanReminders.Length != 0;
        ResumeScans.Text = scanReminders.Length == 1 ? $"Resume meal · {scanReminders[0].Description}"
            : $"Resume meal · {scanReminders.Length} unfinished lists";
        DiaryStatus.Text = status;
        DiaryStatus.IsVisible = status is not null;
        bool refreshActivity = dailyActivity?.Goals != summary.Activity?.Goals || display.HideActivity != summary.Dashboard.HideActivity ||
            display.WatchStyle != summary.Dashboard.WatchStyle || !display.Watch.SequenceEqual(summary.Dashboard.Watch);
        display = summary.Dashboard;
        dailyActivity = summary.Activity;
        consumed = summary.Food.Calories;
        ArrangeSections();
        if (refreshActivity) activity.Refresh();
        showNutrients = display.RememberNutrition && display.ShowNutrients;
        ArrangeTools();
        Greeting.Text = summary.GreetingAt(TimeOnly.FromDateTime(DateTime.Now));
        Greeting.IsVisible = !display.HideGreeting && !string.IsNullOrWhiteSpace(Greeting.Text);
        DailyLink.IsVisible = display.DailyNutritionButton;
        Progress.ShowDashboard(summary, showNutrients);
        UpdateActivityBalance();
        KitchenPanel.IsVisible = false;
        var nextMeal = summary.NextMeal;
        NextMealPanel.IsVisible = nextMeal != null;
        if (nextMeal is { } next)
        {
            NextMealPanel.BindingContext = next;
            NextMealTitle.Text = $"Next planned · {next.Name}";
            NextMealItems.Text = string.Join(", ", next.Draft.Select(entry => entry.Name));
            NextMealEnergy.Text = DiaryMeal.PlanEnergy(next.Draft) + " · Planned";
        }
        var budget = summary.WeeklyBudget;
        BudgetShortcut.BindingContext = budget;
        WeekNotice.IsVisible = summary.CustomDay || summary.CustomWeek != null;
        WeekNotice.Text = summary.CustomDay ? "Custom day targets ›" :
            budget == null && summary.CustomWeek is { } custom ? $"Week targets · {custom.Label} ›" : "Custom week targets ›";
        PlanShortcuts.IsVisible = WeekNotice.IsVisible || budget != null;
        Grid.SetColumnSpan(WeekNotice, budget == null ? 2 : 1);
        BudgetShortcut.IsVisible = budget != null;
        if (budget != null)
        {
            Grid.SetColumn(BudgetShortcut, WeekNotice.IsVisible ? 1 : 0);
            Grid.SetColumnSpan(BudgetShortcut, WeekNotice.IsVisible ? 1 : 2);
            BudgetShortcut.Text = $"Week · {budget.Label(DailyNavigation.Today)} ›";
            SemanticProperties.SetDescription(BudgetShortcut, $"Weekly calorie budget, {budget.Period.Label}, {budget.Label(DailyNavigation.Today)}");
        }
        ShowTargetNotice(summary.TargetUpdate);
        displayedUndo = summary.Undo;
        UndoPanel.IsVisible = displayedUndo is not null;
        if (displayedUndo is { } undo)
            LoggedSummary.Text = $"{undo.Meal ?? "Day plan"} logged · {undo.Count} {(undo.Count == 1 ? "food" : "foods")}";
        if (expandedDay != day || displayReset)
        {
            displayReset = false;
            expandedDay = day;
            expandedMeals.Clear();
            if (display.RememberMeals && display.ExpandedMeals is { } saved)
            {
                expandedMeals.UnionWith(saved);
                medicationsExpanded = display.MedicationsExpanded;
            }
            else
            {
                var firstMeal = summary.Food.Meals.FirstOrDefault(meal => meal.Draft.Count > 0)
                    ?? summary.Food.Meals.FirstOrDefault(meal => meal.HasEntries);
                if (firstMeal is not null)
                    expandedMeals.Add(firstMeal.Name);
                medicationsExpanded = firstMeal is null && summary.Medications.Count > 0;
            }
        }
        else if (Meals.ItemsSource is DiaryMealGroup[] previous)
        {
            // Reveal a newly planned meal on return, without reopening a meal the user collapsed.
            var added = summary.Food.Meals.FirstOrDefault(meal => meal.Draft.Count > 0 &&
                !previous.Any(old => old.Name == meal.Name && old.HasPlan));
            if (added is not null)
                expandedMeals.Add(added.Name);
        }
        ShowMealRows(summary);
        displayedNote = summary.Note;
        NotesButton.IsEnabled = true;
        NoteDot.IsVisible = displayedNote is not null;
        SemanticProperties.SetDescription(NotesButton, $"{(displayedNote is null ? "Write" : "Edit")} diary notes for {day:D}");
        MedicationSection.IsVisible = true;
        EmptyMedicationLog.IsVisible = summary.Medications.Count == 0;
        MedicationCount.Text = summary.Medications.Count.ToString("N0", CultureInfo.CurrentCulture);
        ShowMedications();
        if (BindableLayout.GetItemsSource(MedicationRows) is not IReadOnlyList<MedicationLog> previousLogs ||
            !previousLogs.SequenceEqual(summary.Medications))
            BindableLayout.SetItemsSource(MedicationRows, summary.Medications);
        FastingTimer.Show(summary.Fasting);
        WaterTool.Show(summary.Water);
        displayedStreak = summary.Streak;
        loggedToday = summary.Food.Calories.Logged.EntryCount > 0 && day == DailyNavigation.Today;
        if (!loggedToday || !displayedStreak.HasValue) DismissStreakCelebration();
        StreakChip.IsVisible = displayedStreak.HasValue && !TodayButton.IsVisible;
        if (displayedStreak is { } streak)
        {
            FitDayActions();
            SemanticProperties.SetDescription(StreakSummary,
                $"Diary streak, current {DiaryStreak.Format(streak.Current)}, longest {DiaryStreak.Format(streak.Longest)}");
        }
    }

    private void ShowMealRows(DailyOverview summary)
    {
        var meals = summary.Food.Meals;
        // Notes, water, profile edits and returning to the app often leave every
        // meal intact. Keep the existing adapter, scroll position and native views.
        if (Meals.ItemsSource is DiaryMealGroup[] current && current.Length == meals.Count &&
            current.Select((group, i) => group.Matches(meals[i], expandedMeals.Contains(group.Name),
                summary.YesterdayMeals.Contains(group.Name))).All(same => same))
        {
            foreach (var group in current) group.SetNutritionMode(showNutrients);
            return;
        }
        Meals.ItemsSource = meals.Select(meal =>
            new DiaryMealGroup(meal, expandedMeals.Contains(meal.Name), showNutrients, summary.YesterdayMeals.Contains(meal.Name))).ToArray();
    }

    private void ShowDate(DateOnly selected, DateOnly today)
    {
        if (day != selected)
        {
            CloseSummary();
            ClearWaterUndo();
        }
        day = selected;
        FitDate(today);
        SemanticProperties.SetDescription(DateButton, $"Choose diary date, {day:D}");
        bool isToday = selected == today;
        TodayButton.IsVisible = !isToday;
        StreakChip.IsVisible = isToday && displayedStreak.HasValue;
    }

    private void DateBarResized(object? sender, EventArgs e) => FitDayActions();

    private void FitDayActions()
    {
        if (DateBar.Width <= 0 || StreakSummary == null) return;
        var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
        // Reserve space for the calendar, the short date and the theme button
        // before sizing the streak or the return-to-today action.
        double available = Math.Max(86, DateBar.Width - 56 - (36 + 51 * scale));
        TodayButton.FontSize = DashboardSettings.ActionTextSize(available - 12, scale, 12, 5.45);
        if (displayedStreak is not { } streak) return;
        var full = $"{streak.Current:N0}-day streak";
        var compact = DiaryStreak.Format(streak.Current);
        var text = available >= 32 + full.Length * 6.25 * scale ? full : compact;
        StreakSummary.Text = text;
        StreakSummary.FontSize = DashboardSettings.ActionTextSize(available - 32, scale, 12, text.Length * .56);
    }

    private void DateHostResized(object? sender, EventArgs e)
    {
        if (SelectedDate != null && day != default) FitDate(DailyNavigation.Today);
    }

    private void FitDate(DateOnly today)
    {
        // Allow for padding, the calendar icon and its gap. Measure the actual localized
        // text at the system font scale, retaining the full date for screen readers.
        double space = DateHost.Width - 36;
        var label = SelectedDate.Handler?.PlatformView as Android.Widget.TextView;
        double density = label?.Resources?.DisplayMetrics?.Density ?? 1;
        SelectedDate.Text = DashboardDate.Caption(day, today, CultureInfo.CurrentCulture,
            text => space <= 0 || label?.Paint == null || label.Paint.MeasureText(text) <= space * density);
    }

    private async void DashboardRecipesClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new RecipeLibraryPage(diary, catalog, day, null, EntryDestination.Diary), PremiumFeature.Recipes);

    private async void DashboardPlanClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new MealPlanWeekPage(diary, catalog, day, mainNavigation.SelectDay), PremiumFeature.Meals);

    private async void MovePlannedClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DiaryMealGroup { HasPlan: true } group })
            await OpenDiaryPageAsync(() => new MoveMealDraftPage(diary, group.Draft, mainNavigation.SelectDay), PremiumFeature.Meals);
    }

    private async void PlannedFoodTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is DiaryEntry item)
            await EditPlannedAsync([item]);
    }

    private async void EditPlannedClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DiaryMealGroup { HasPlan: true } group })
            await EditPlannedAsync(group.Draft);
    }

    private async Task EditPlannedAsync(IReadOnlyList<DiaryEntry> draft)
    {
        if (opening || day != displayedDay)
            return;
        opening = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            var entry = draft[0];
            if (draft.Count > 1)
            {
                var choices = draft.Select((item, i) => $"{i + 1}. {item.Name} · {item.PortionDescription}").ToArray();
                int index = Array.IndexOf(choices, await DisplayActionSheetAsync("Edit planned food", "Cancel", null, choices));
                if (index < 0) return;
                entry = draft[index];
            }
            if (day != entry.Day) return;
            if (entry.LeftoverId is not string id)
                await Navigation.PushAsync(new EntryPage(diary, day, original: entry, destination: EntryDestination.Draft, recipeCatalog: catalog));
            else if (await Task.Run(() => diary.ReadLeftover(id)) is { } batch && Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PushAsync(new LeftoverPage(diary, batch, day, entry.Meal, destination: EntryDestination.Draft,
                    editing: entry, selectDay: mainNavigation.SelectDay));
            else
                await RefreshSelectedDayAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Meal plan", "Reopen the day to review this portion.", "OK");
        }
        finally { opening = false; }
    }

    private async void UndoMealLogClicked(object? sender, EventArgs e)
    {
        if (opening || displayedUndo is not { } undo || undo.Day != day || day != displayedDay)
            return;
        opening = true;
        try
        {
            string message = $"Return {undo.Count} {(undo.Count == 1 ? "food" : "foods")} to the plan for {day:D}?";
            if (undo.HasLeftovers)
                message += " The original leftover portions will be reserved again.";
            message += "\n\nCopies already sent to Windows stay there.";
            if (!await DisplayAlertAsync("Undo logging?", message, "Undo", "Cancel") || day != undo.Day
                || Navigation.NavigationStack.LastOrDefault() != this)
                return;
            bool restored = await Task.Run(() => diary.TryUndoMealLog(undo));
            await RefreshSelectedDayAsync();
            if (!restored)
                await DisplayAlertAsync("Plan changed", "This log can no longer be undone.", "OK");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or InvalidOperationException)
        {
            await RefreshSelectedDayAsync();
            await DisplayAlertAsync("Couldn’t undo logging", "Review your diary and plan before trying again.", "OK");
        }
        finally { opening = false; }
    }

    private async void LogPlannedClicked(object? sender, EventArgs e) => await FinishMealAsync(sender, log: true);
    private async void SkipPlannedClicked(object? sender, EventArgs e) => await FinishMealAsync(sender, log: false);

    private async Task FinishMealAsync(object? sender, bool log)
    {
        if (opening || displayedDay != day || sender is not Button { CommandParameter: DiaryMealGroup { HasPlan: true } group })
            return;
        var selected = day;
        opening = true;
        try
        {
            // Existing plans remain visible. Skipping can release reserved portions
            // even when turning a plan into new diary entries is locked.
            if (log && !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            string action = log ? "Log" : "Skip";
            string note = log ? "Add only these foods to your diary." : "Remove only these foods from the plan. Logged foods stay unchanged.";
            if (group.Draft.Any(f => f.HasLeftover))
                note += log ? " This uses the reserved portions and ends undo for those cooks." : " Reserved portions will be released.";
            if (log)
                note += await Task.Run(() => diary.ReadReviewedPlan(selected, group.Name).Review.BeforeLogging);
            if (day != selected || Navigation.NavigationStack.LastOrDefault() != this)
                return;
            var foods = string.Join("\n", group.Draft.Select(f => f.Name + (f.HasPortion ? " · " + f.PortionDescription : "")));
            if (!await DisplayAlertAsync($"{action} {group.Name}?", $"{selected:D}\n{foods}\n\n{note}", action, "Cancel")
                || day != selected || Navigation.NavigationStack.LastOrDefault() != this)
                return;
            if (log && !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            await Task.Run(() => diary.FinishPlannedMeal(selected, group.Name, group.Draft, log));
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await RefreshSelectedDayAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or InvalidOperationException)
        {
            await RefreshSelectedDayAsync();
            await DisplayAlertAsync("Review meal", "No new changes were saved. Review the plan and try again.", "OK");
        }
        finally { opening = false; }
    }

    private void NutritionModeChanged(object? sender, bool nutrients)
    {
        showNutrients = nutrients;
        if (display.RememberNutrition)
            SaveDisplay(display with { ShowNutrients = nutrients });
        if (Meals.ItemsSource is DiaryMealGroup[] groups)
        {
            foreach (var group in groups)
                group.SetNutritionMode(nutrients);
        }
    }

    private void MealToggleClicked(object? sender, EventArgs e)
    {
        if (displayedDay != day || sender is not Button { CommandParameter: DiaryMealGroup group })
            return;
        if (group.IsExpanded)
            expandedMeals.Remove(group.Name);
        else
            expandedMeals.Add(group.Name);
        group.SetExpanded(!group.IsExpanded);
        RememberExpansion();
    }

    private void MedicationToggleClicked(object? sender, EventArgs e)
    {
        medicationsExpanded = !medicationsExpanded;
        RememberExpansion();
        ShowMedications();
    }

    private void ShowMedications()
    {
        MedicationBody.IsVisible = medicationsExpanded;
        MedicationChevron.Symbol = medicationsExpanded ? AppGlyph.ChevronUp : AppGlyph.ChevronDown;
        SemanticProperties.SetDescription(ToggleMedications,
            $"{(medicationsExpanded ? "Collapse" : "Expand")} medications and supplements, {MedicationCount.Text} logged");
    }

    private async void TodayClicked(object? sender, EventArgs e)
    {
        var today = DailyNavigation.Today;
        if (opening || day == today)
            return;
        mainNavigation.SelectDay(today);
        await RefreshSelectedDayAsync();
    }

    private async void CalendarClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new DiaryCalendarPage(diary, day, mainNavigation.SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void WaterClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new WaterPage(diary, day));
        }
        finally
        {
            opening = false;
        }
    }

    private async void FastingClicked(object? sender, EventArgs e)
    {
        if (opening || displayedDay != day) return;
        opening = true;
        try { await FastingPage.OpenAsync(this, diary); }
        finally { opening = false; }
    }

    private async void FastingRunningRequested(object? sender, bool running)
    {
        if (opening || day != DailyNavigation.Today)
            return;
        FastingTimer.SetBusy(true);
        try
        {
            if (running && !await PremiumAccess.RequireAsync(this, PremiumFeature.Fasting)) return;
            var plan = await Task.Run(() => diary.SetFastingRunning(running, DateTimeOffset.UtcNow, TimeZoneInfo.Local));
            await FastingReminders.RefreshAsync(running ? plan?.Manual?.Start : null);
            if (day == DailyNavigation.Today && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                FastingTimer.Show(plan);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Fasting", "The timer could not be updated. Try again.", "OK");
        }
        finally
        {
            FastingTimer.SetBusy(false);
        }
    }

    private async void ProfileClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(new ProfilePage(diary)); }
        finally { opening = false; }
    }

    private async void StreakClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try { await ShowStreakAsync(); }
        finally { opening = false; }
    }

    private async Task ShowStreakAsync()
    {
        try
        {
            var history = await Task.Run(diary.ReadStreakHistory);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PushAsync(new StreakPage(diary, history));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await DisplayAlertAsync("Diary streak unavailable", "Try changing the setting again.", "OK");
        }
    }

    private async void CheckInClicked(object? sender, EventArgs e) =>
        await mainNavigation.OpenQuickActionAsync(this, QuickAddAction.CheckIn);

    private async void BarcodeClicked(object? sender, EventArgs e) =>
        await mainNavigation.OpenQuickActionAsync(this, QuickAddAction.Barcode);

    private async void NotesClicked(object? sender, EventArgs e)
    {
        if (opening || displayedDay != day)
            return;
        opening = true;
        try { await Navigation.PushModalAsync(new DiaryNotePage(diary, day, displayedNote)); }
        finally { opening = false; }
    }

    private async void InspectNutrient(object? sender, DiaryNutrient nutrient)
    {
        if (opening || displayedDay != day) return;
        opening = true;
        try { await Navigation.PushAsync(new NutrientDayPage(diary, catalog, day, nutrient, Progress.Projected)); }
        finally { opening = false; }
    }

    private async void NutrientsClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            var selected = await Task.Run(diary.ReadDiaryNutrients);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PushAsync(new DiaryNutrientsPage(diary, selected));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Diary nutrients unavailable", "Try opening the nutrient choices again.", "OK");
        }
        finally { opening = false; }
    }

    private async void MedicationTrackerClicked(object? sender, EventArgs e)
    {
        medicationsExpanded = true;
        RememberExpansion();
        ShowMedications();
        await OpenDiaryPageAsync(() => new MedicationTrackerPage(diary, day));
    }

    private async void EditMedicationClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: MedicationLog log } && log.Day == day)
            await OpenDiaryPageAsync(() => new MedicationEditorPage(diary, log));
    }

    private async Task OpenDiaryPageAsync(Func<ContentPage> createPage, PremiumFeature? feature = null)
    {
        if (opening || displayedDay != day)
            return;
        opening = true;
        try
        {
            if (feature is { } required && !await PremiumAccess.RequireAsync(this, required)) return;
            await Navigation.PushAsync(createPage());
        }
        finally { opening = false; }
    }

    private async void CopyDayClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(new CopyDayPage(diary, day)); }
        finally { opening = false; }
    }

    private async void SettingsClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            var choice = await DisplayActionSheetAsync("Settings", "Close", null,
                "CalorieContext Premium", "Help Centre", "Copy day", "Intermittent fasting",
                "Meal planner", "Saved meals", "Pantry", "Diary streak", "Celebrations", "Home screen widgets", "USDA search",
                "Import Android backup", "Export Android backup", "Restore Windows backup",
                "Export diary to Windows", "Encrypted diary transfer", "Notifications", "Activities",
                "Themes", "Dashboard", "Diary storage", "Privacy and permissions", "Version", "About");
            if (choice is null or "Close") return;
            if (choice == "Diary streak")
            {
                await ShowStreakAsync();
                return;
            }
            if (choice == "Intermittent fasting")
            {
                await FastingPage.OpenAsync(this, diary);
                return;
            }
            if (PremiumFeatures.SettingsFeature(choice) is { } feature && !await PremiumAccess.RequireAsync(this, feature))
                return;
            await displayWrite;
            if (choice is "Import Android backup" or "Dashboard") displayReset = true;

            ContentPage? page = choice switch
            {
                "Themes" when Application.Current is App app => new ThemesPage(app),
                "CalorieContext Premium" => new PremiumPage(),
                "Help Centre" => new HelpCentrePage(StartWalkthroughAsync),
                "Celebrations" => new CelebrationSettingsPage(),
                "About" => new AboutPage(() => StartWalkthroughAsync(0, false)),
                "Dashboard" => new DashboardSettingsPage(diary, display),
                "Home screen widgets" => new WidgetSettingsPage(),
                "Privacy and permissions" => new PrivacyPage(),
                "Diary storage" => new DiaryMaintenancePage(diary),
                "Version" => new VersionPage(),
                "Notifications" => new NotificationSettingsPage(),
                "Activities" => new ActivityPage(diary, day),
                "Restore Windows backup" => new BackupImportPage(diary, mainNavigation.SelectDay),
                "Export diary to Windows" => new DiaryTransferPage(diary, day),
                "Encrypted diary transfer" => new DiaryTransferPage(diary, day, mainNavigation.SelectDay),
                "Export Android backup" => new BackupExportPage(diary),
                "Import Android backup" => new BackupRestorePage(diary, mainNavigation.SelectDay),
                "Meal planner" => new MealPlanWeekPage(diary, catalog, day, mainNavigation.SelectDay),
                "Pantry" => new PantryPage(diary, catalog, day),
                "Copy day" => new CopyDayPage(diary, day),
                "Saved meals" => new SavedMealsPage(diary, catalog, day),
                "USDA search" => new UsdaApiKeyPage(),
                _ => null
            };
            if (page is not null)
                await Navigation.PushAsync(page);
        }
        finally
        {
            opening = false;
        }
    }

    private async void SaveMealClicked(object? sender, EventArgs e)
    {
        if (opening || displayedDay != day || sender is not Button { CommandParameter: string meal })
            return;
        opening = true;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            var selectedDay = day;
            string? name = await DisplayPromptAsync("Save meal", $"Name the foods logged for {meal} on {selectedDay:m}.",
                "Save", "Cancel", "Meal name", SavedMeal.MaxNameLength);
            if (name is null)
                return;
            if (string.IsNullOrWhiteSpace(name))
            {
                await DisplayAlertAsync("Meal name needed", "Enter a name for the saved meal.", "OK");
                return;
            }

            if (day != selectedDay || Navigation.NavigationStack.LastOrDefault() != this ||
                !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
            await Task.Run(() => diary.SaveMeal(selectedDay, meal, name));
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PushAsync(new SavedMealsPage(diary, catalog, selectedDay));
        }
        catch (InvalidOperationException error)
        {
            await DisplayAlertAsync("Meal could not be saved", error.Message, "OK");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Meal could not be saved", "Try saving the meal again.", "OK");
        }
        finally
        {
            opening = false;
        }
    }

    private async void AddMealFoodClicked(object? sender, EventArgs e)
    {
        if (opening || day != displayedDay || sender is not Button { CommandParameter: string meal }) return;
        var target = day;
        opening = true;
        try
        {
            var last = target.DayNumber == 0 ? null : await Task.Run(() => diary.PastMeals(target.AddDays(-1), meal, 0).FirstOrDefault());
            bool hasFoods = Meals.ItemsSource is DiaryMealGroup[] groups && groups.Any(g => g.Name == meal && g.HasEntries);
            if (day != target || Navigation.NavigationStack.LastOrDefault() != this) return;
            string repeat = $"Repeat last · {last?.Day:MMM d}";
            var options = new List<string> { "Add food" };
            if (last != null) options.AddRange([repeat, "Frequent meals", "Meal history"]);
            if (hasFoods) options.Add("Manage foods");
            var choice = options.Count == 1 ? "Add food" : await DisplayActionSheetAsync(meal, "Cancel", null, options.ToArray());
            if (day != target || !options.Contains(choice) || Navigation.NavigationStack.LastOrDefault() != this) return;
            if (choice == "Manage foods") { await ShowBatchPageAsync(meal); return; }
            expandedMeals.Add(meal);
            RememberExpansion();
            if (choice == "Add food") await Navigation.PushAsync(new FoodSearchPage(diary, catalog, day, meal));
            else await Navigation.PushAsync(new MealHistoryPage(diary, target, meal, (review, receipt) =>
            {
                expandedMeals.Add(review.Meal);
                RememberExpansion();
                OfferFoodUndo(target, $"Added {receipt.Added.Length} to {review.Meal}", () => diary.UndoQuickLog(receipt));
            }, choice == repeat ? last : null, choice == "Frequent meals", fromDashboard: true));
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not open meal", "Reopen the diary and try again.", "OK"); }
        finally { opening = false; }
    }

    private Func<bool>? foodUndo;
    private DateOnly undoSource;

    private void OfferFoodUndo(DateOnly source, string text, Func<bool> undo)
    {
        undoSource = source;
        foodUndo = undo;
        FoodUndoMessage.Text = text;
        FoodUndoPanel.IsVisible = day == source;
        if (onScreen && day == source) SemanticScreenReader.Default.Announce(text + ". Undo available.");
    }

    private void DismissFoodUndoClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        foodUndo = null;
        FoodUndoPanel.IsVisible = false;
    }

    private async void UndoFoodChangeClicked(object? sender, EventArgs e)
    {
        if (opening || foodUndo is not { } undo || day != undoSource || day != displayedDay) return;
        opening = true;
        try
        {
            var ok = await Task.Run(undo);
            foodUndo = null;
            FoodUndoPanel.IsVisible = false;
            if (!ok) await DisplayAlertAsync("Diary changed", "The affected foods have changed. Nothing was undone.", "OK");
            else if (onScreen) SemanticScreenReader.Default.Announce("Food change undone.");
            await RefreshSelectedDayAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not undo", "Review the diary and try again.", "OK"); }
        finally { opening = false; }
    }

    private async Task ManageFoodsAsync(string? meal)
    {
        if (opening || day != displayedDay) return;
        opening = true;
        try { await ShowBatchPageAsync(meal); }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not open foods", "Reopen the diary and try again.", "OK"); }
        finally { opening = false; }
    }

    private async Task ShowBatchPageAsync(string? meal)
    {
        var source = day;
        var foods = await Task.Run(() => diary.ReadDay(source));
        if (day != source || Navigation.NavigationStack.LastOrDefault() != this) return;
        if (foods.Count == 0) { await DisplayAlertAsync("Manage foods", "No foods logged on this date.", "OK"); return; }
        await Navigation.PushAsync(new BatchFoodsPage(diary, source, foods, meal, receipt =>
        {
            var review = receipt.Review;
            string verb = review.Action switch { BatchAction.Move => "Moved", BatchAction.Copy => "Copied", _ => "Deleted" };
            if (review.Target == source && review.Meal != null) { expandedMeals.Add(review.Meal); RememberExpansion(); }
            OfferFoodUndo(source, $"{verb} {review.Description}", () => diary.UndoBatch(receipt));
        }));
    }

    private async void EditTapped(object? sender, EventArgs e)
    {
        if (opening || sender is not BindableObject { BindingContext: DiaryEntry entry } || entry.Day != day)
            return;

        opening = true;
        try { await EditLoggedFoodAsync(entry); }
        catch (IOException)
        {
            await DisplayAlertAsync("Food catalog unavailable", "Reopen CalorieContext and try again.", "OK");
        }
        finally
        {
            opening = false;
        }
    }
}
