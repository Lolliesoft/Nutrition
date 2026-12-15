using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DailyNavigation mainNavigation;
    private readonly SharedDiaryUpdateCheck sharedDiaryCheck;
    private SharedDiaryNotice sharedDiaryNotice;
    private bool opening;
    private int refreshVersion;
    private DateOnly day;
    private DateOnly? displayedDay;
    private DiaryStreak? displayedStreak;
    private string? displayedNote;
    private readonly HashSet<string> expandedMeals = new(StringComparer.OrdinalIgnoreCase);
    private DateOnly? expandedDay;
    private bool medicationsExpanded;
    private bool showNutrients;

    internal DiaryPage(DiaryStore diary, FoodCatalog catalog, DailyNavigation mainNavigation)
    {
        InitializeComponent();
        this.diary = diary;
        this.catalog = catalog;
        this.mainNavigation = mainNavigation;
        sharedDiaryCheck = new(token => AndroidSharedDiaryFolder.CheckForUpdates(diary, token), ShowSharedDiaryNotice);
        Progress.ProfileRequested += ProfileClicked;
        Progress.NutrientsRequested += NutrientsClicked;
        Progress.NutritionModeChanged += NutritionModeChanged;
        Progress.SummaryRequested += SummaryRequested;
        FastingTimer.RunningRequested += FastingRunningRequested;
        ShowDate(mainNavigation.Day, DailyNavigation.Today);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        RefreshSharedDiaryNotice();
        await RefreshSelectedDayAsync();
    }

    protected override void OnDisappearing()
    {
        refreshVersion++;
        CancelSharedDiaryCheck();
        FastingTimer.Pause();
        base.OnDisappearing();
    }

    internal void RefreshSharedDiaryNotice() => _ = sharedDiaryCheck.RefreshAsync();

    internal void CancelSharedDiaryCheck() => sharedDiaryCheck.Cancel();

    private void ShowSharedDiaryNotice(SharedDiaryCheckResult result)
    {
        var notice = result.Notice;
        sharedDiaryNotice = notice;
        SharedDiaryNoticeButton.IsVisible = notice != SharedDiaryNotice.None;
        SharedDiaryNoticeButton.Text = notice == SharedDiaryNotice.UpdateAvailable
            ? SharedDiaryUpdateCheck.PendingLabel(result.PendingCount) : SharedDiaryUpdateCheck.ReconnectLabel;
        SemanticProperties.SetHint(SharedDiaryNoticeButton, notice == SharedDiaryNotice.UpdateAvailable
            ? "Open the shared diary inbox" : SharedDiaryUpdateCheck.FolderUnavailable);
    }

    private async void SharedDiaryNoticeClicked(object? sender, EventArgs e)
    {
        if (opening || sharedDiaryNotice == SharedDiaryNotice.None)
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

    internal async Task RefreshSelectedDayAsync()
    {
        var selected = mainNavigation.Day;
        var today = DailyNavigation.Today;
        ShowDate(selected, today);
        int request = ++refreshVersion;
        if (displayedDay != selected)
        {
            displayedDay = null;
            ShowDiary(null, "Loading diary…");
        }

        DailyOverview? summary = null;
        string? status = null;
        try
        {
            summary = await Task.Run(() => diary.ReadDailyOverview(selected, today));
            if (summary.Food.Calories.Logged.EntryCount == 0 && summary.Projection is null)
                status = "No foods logged for this day.";
        }
        catch (InvalidDataException error)
        {
            status = error.Message;
        }
        catch (SqliteException)
        {
            status = "The diary could not load. Reopen CalorieContext and try again.";
        }

        if (request != refreshVersion)
            return;

        displayedDay = selected;
        ShowDiary(summary, status);
    }

    private void ShowDiary(DailyOverview? summary, string? status)
    {
        DiaryStatus.Text = status;
        DiaryStatus.IsVisible = status is not null;
        Progress.ShowDashboard(summary);
        if (summary is not null && expandedDay != day)
        {
            expandedDay = day;
            expandedMeals.Clear();
            var firstMeal = summary.Food.Meals.FirstOrDefault(meal => meal.Draft.Count > 0)
                ?? summary.Food.Meals.FirstOrDefault(meal => meal.HasEntries);
            if (firstMeal is not null)
                expandedMeals.Add(firstMeal.Name);
            medicationsExpanded = firstMeal is null && summary.Medications.Count > 0;
        }
        else if (summary is not null && Meals.ItemsSource is DiaryMealGroup[] previous)
        {
            // Reveal a newly planned meal on return, without reopening a meal the user collapsed.
            var added = summary.Food.Meals.FirstOrDefault(meal => meal.Draft.Count > 0 &&
                !previous.Any(old => old.Name == meal.Name && old.HasPlan));
            if (added is not null)
                expandedMeals.Add(added.Name);
        }
        Meals.ItemsSource = summary?.Food.Meals.Select(meal =>
            new DiaryMealGroup(meal, expandedMeals.Contains(meal.Name), showNutrients)).ToArray();
        displayedNote = summary?.Note;
        NotesButton.IsEnabled = summary is not null;
        NoteDot.IsVisible = displayedNote is not null;
        SemanticProperties.SetDescription(NotesButton, $"{(displayedNote is null ? "Write" : "Edit")} diary notes for {day:D}");
        MedicationSection.IsVisible = summary is not null;
        EmptyMedicationLog.IsVisible = summary?.Medications.Count == 0;
        MedicationCount.Text = summary?.Medications.Count.ToString("N0", CultureInfo.CurrentCulture);
        ShowMedications();
        BindableLayout.SetItemsSource(MedicationRows, summary?.Medications);
        FastingTimer.Show(summary?.Fasting);
        WaterButton.IsEnabled = summary is not null;
        WaterTotal.Text = summary?.Water is { } water
            ? water.Goal is int goal ? $"{water.Millilitres:N0} / {WaterEntry.Format(goal)}"
                : WaterEntry.Format(water.Millilitres)
            : "Water";
        WaterMeter.IsVisible = summary?.Water.Goal is > 0;
        if (summary?.Water is { Goal: > 0 } waterWithGoal)
            WaterMeter.Progress = Math.Clamp((double)waterWithGoal.Millilitres / waterWithGoal.Goal.Value, 0, 1);
        SemanticProperties.SetDescription(WaterButton, summary is null ? "Log water" : $"Log water, {WaterTotal.Text}");
        displayedStreak = summary?.Streak;
        StreakChip.IsVisible = displayedStreak.HasValue && !TodayButton.IsVisible;
        if (displayedStreak is { } streak)
        {
            StreakSummary.Text = $"{streak.Current:N0}-day streak";
            SemanticProperties.SetDescription(StreakSummary,
                $"Diary streak, current {DiaryStreak.Format(streak.Current)}, longest {DiaryStreak.Format(streak.Longest)}");
        }
    }

    private void ShowDate(DateOnly selected, DateOnly today)
    {
        day = selected;
        DateButton.Text = (selected == today ? "Today · " + day.ToString("ddd, MMM d", CultureInfo.CurrentCulture)
            : day.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture)) + "  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose diary date, {day:D}");
        bool isToday = selected == today;
        TodayButton.IsVisible = !isToday;
        StreakChip.IsVisible = isToday && displayedStreak.HasValue;
    }

    private void QuickToolsResized(object? sender, EventArgs e)
    {
        double width = QuickTools.Width;
        CheckTool.IsVisible = width >= 337;
        CopyTool.IsVisible = FastTool.IsVisible = width >= 379;
        MoreTools.IsVisible = !CopyTool.IsVisible;
    }

    private async void MoreToolsClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        string[] hidden = CheckTool.IsVisible ? ["Intermittent fasting", "Copy day"] : ["Check-in", "Intermittent fasting", "Copy day"];
        var choice = await DisplayActionSheetAsync("Diary shortcuts", "Cancel", null, hidden);
        if (choice == "Check-in") CheckInClicked(sender, e);
        if (choice == "Intermittent fasting") FastingClicked(sender, e);
        if (choice == "Copy day") CopyDayClicked(sender, e);
    }

    private async void DashboardRecipesClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new RecipeLibraryPage(diary, catalog, day, null, EntryDestination.Diary));

    private async void DashboardPlanClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new MealPlanWeekPage(diary, catalog, day, mainNavigation.SelectDay));

    private async void MovePlannedClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DiaryMealGroup { HasPlan: true } group })
            await OpenDiaryPageAsync(() => new MoveMealDraftPage(diary, group.Draft, mainNavigation.SelectDay));
    }

    private async void EditPlannedClicked(object? sender, EventArgs e)
    {
        if (opening || day != displayedDay || sender is not Button { CommandParameter: DiaryMealGroup { HasPlan: true } group })
            return;
        opening = true;
        try
        {
            var entry = group.Draft[0];
            if (group.Draft.Count > 1)
            {
                var choices = group.Draft.Select((item, i) => $"{i + 1}. {item.Name} · {item.PortionDescription}").ToArray();
                int index = Array.IndexOf(choices, await DisplayActionSheetAsync("Edit planned food", "Cancel", null, choices));
                if (index < 0) return;
                entry = group.Draft[index];
            }
            if (day != entry.Day) return;
            if (entry.LeftoverId is not string id)
                await Navigation.PushAsync(new EntryPage(diary, day, original: entry, destination: EntryDestination.Draft));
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

    private async void SummaryRequested(object? sender, EventArgs e)
    {
        if (opening || displayedDay != day)
            return;
        var choice = await DisplayActionSheetAsync("Dashboard summary", "Cancel", null, "Macros", "Nutrients", "Customize nutrients");
        if (Navigation.NavigationStack.LastOrDefault() == this)
            Progress.SelectSummary(choice);
    }

    private void NutritionModeChanged(object? sender, bool nutrients)
    {
        showNutrients = nutrients;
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
    }

    private void MedicationToggleClicked(object? sender, EventArgs e)
    {
        medicationsExpanded = !medicationsExpanded;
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

    private async void FastingClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new FastingPage(diary));

    private async void FastingRunningRequested(object? sender, bool running)
    {
        if (opening || day != DailyNavigation.Today)
            return;
        FastingTimer.SetBusy(true);
        try
        {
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
        try { await ShowStreakAsync(ReferenceEquals(sender, StreakSummary)); }
        finally { opening = false; }
    }

    private async Task ShowStreakAsync(bool showSummary)
    {
        try
        {
            if (showSummary && displayedStreak is { } streak)
            {
                await DisplayAlertAsync("Diary streak",
                    $"Current streak {DiaryStreak.Format(streak.Current)}\nLongest streak {DiaryStreak.Format(streak.Longest)}", "Done");
                return;
            }
            bool visible = await Task.Run(diary.IsStreakVisible);
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                return;
            bool accepted = await DisplayAlertAsync("Diary streak",
                "Each date through today with food logged counts toward your streak. Tap the badge to see your current and longest streaks.",
                visible ? "Hide streak" : "Show streak", "Cancel");
            if (accepted)
            {
                await Task.Run(() => diary.SetStreakVisible(!visible));
                if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                    await RefreshSelectedDayAsync();
            }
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
        ShowMedications();
        await OpenDiaryPageAsync(() => new MedicationTrackerPage(diary, day));
    }

    private async void EditMedicationClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: MedicationLog log } && log.Day == day)
            await OpenDiaryPageAsync(() => new MedicationEditorPage(diary, log));
    }

    private async Task OpenDiaryPageAsync(Func<ContentPage> createPage)
    {
        if (opening || displayedDay != day)
            return;
        opening = true;
        try { await Navigation.PushAsync(createPage()); }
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
            var choice = await DisplayActionSheetAsync("Settings", "Close", null, "Themes", "Import Android backup",
                "Export Android backup", "Restore Windows backup", "Export diary to Windows", "Encrypted diary transfer", "Saved Meals", "Meal planner", "Pantry", "Copy day",
                "Intermittent fasting", "Diary streak", "Turn on notifications", "Activities", "USDA search");
            if (choice == "Diary streak")
            {
                await ShowStreakAsync(showSummary: false);
                return;
            }
            if (choice == "Turn on notifications")
            {
                if (await HealthReminders.RequestAppAccessAsync())
                {
                    await Task.WhenAll(HealthReminders.RefreshAsync(), FastingReminders.RefreshAsync());
                    await DisplayAlertAsync("Notifications", "CalorieContext notifications are on.", "OK");
                }
                else if (await DisplayAlertAsync("Notifications", "Turn on CalorieContext notifications in Android Settings.",
                             "Open settings", "Cancel"))
                {
                    AppInfo.Current.ShowSettingsUI();
                }
                return;
            }

            ContentPage? page = choice switch
            {
                "Themes" when Application.Current is App app => new ThemesPage(app),
                "Activities" => new ActivityPage(diary, day),
                "Restore Windows backup" => new BackupImportPage(diary, mainNavigation.SelectDay),
                "Export diary to Windows" => new DiaryTransferPage(diary, day),
                "Encrypted diary transfer" => new DiaryTransferPage(diary, day, mainNavigation.SelectDay),
                "Export Android backup" => new BackupExportPage(diary),
                "Import Android backup" => new BackupRestorePage(diary, mainNavigation.SelectDay),
                "Meal planner" => new MealPlanWeekPage(diary, catalog, day, mainNavigation.SelectDay),
                "Pantry" => new PantryPage(diary, catalog, day),
                "Copy day" => new CopyDayPage(diary, day),
                "Saved Meals" => new SavedMealsPage(diary, day),
                "Intermittent fasting" => new FastingPage(diary),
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

            await Task.Run(() => diary.SaveMeal(selectedDay, meal, name));
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PushAsync(new SavedMealsPage(diary, selectedDay));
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
        if (sender is Button { CommandParameter: string meal })
        {
            expandedMeals.Add(meal);
            await OpenFoodSearchAsync(meal);
        }
    }

    private async Task OpenFoodSearchAsync(string? meal = null)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new FoodSearchPage(diary, catalog, day, meal));
        }
        finally
        {
            opening = false;
        }
    }

    private async void EditTapped(object? sender, TappedEventArgs e)
    {
        if (opening || sender is not BindableObject { BindingContext: DiaryEntry entry })
            return;

        opening = true;
        try
        {
            CatalogFood? food = null;
            if (entry.FoodId is int id)
                food = await catalog.GetAsync(id);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PushAsync(new EntryPage(diary, entry.Day, food, entry));
        }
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
