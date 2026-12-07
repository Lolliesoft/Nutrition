using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DailyNavigation mainNavigation;
    private bool opening;
    private int refreshVersion;
    private DateOnly day;
    private DateOnly? displayedDay;
    private DiaryStreak? displayedStreak;
    private string? displayedNote;

    internal DiaryPage(DiaryStore diary, FoodCatalog catalog, DailyNavigation mainNavigation)
    {
        InitializeComponent();
        this.diary = diary;
        this.catalog = catalog;
        this.mainNavigation = mainNavigation;
        Progress.ProfileRequested += ProfileClicked;
        Progress.NutrientsRequested += NutrientsClicked;
        FastingTimer.RunningRequested += FastingRunningRequested;
        ShowDate(mainNavigation.Day, DailyNavigation.Today);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshSelectedDayAsync();
    }

    protected override void OnDisappearing()
    {
        refreshVersion++;
        FastingTimer.Pause();
        base.OnDisappearing();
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
            if (summary.Food.Calories.Logged.EntryCount == 0)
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
        Progress.Show(summary?.Food);
        Meals.ItemsSource = summary?.Food.Meals;
        displayedNote = summary?.Note;
        NotesButton.IsEnabled = summary is not null;
        if (displayedNote is null)
            NotesButton.BackgroundColor = Colors.Transparent;
        else
            NotesButton.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        SemanticProperties.SetDescription(NotesButton, $"{(displayedNote is null ? "Write" : "Edit")} diary notes for {day:D}");
        MedicationSection.IsVisible = summary is not null;
        EmptyMedicationLog.IsVisible = summary?.Medications.Count == 0;
        BindableLayout.SetItemsSource(MedicationRows, summary?.Medications);
        FastingTimer.Show(summary?.Fasting);
        WaterCard.IsVisible = summary is not null;
        WaterTotal.Text = summary?.Water is { } water
            ? water.Goal is int goal ? $"{WaterEntry.Format(water.Millilitres)} / {WaterEntry.Format(goal)}"
                : $"{WaterEntry.Format(water.Millilitres)} logged"
            : null;
        displayedStreak = summary?.Streak;
        StreakChip.IsVisible = displayedStreak.HasValue;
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
        DiaryHeading.Text = day == today ? "Today" : "Food diary";
        TodayButton.IsVisible = day != today;
        DateButton.Text = day.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture) + "  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose diary date, {day:D}");
    }

    private async void TodayClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        mainNavigation.SelectDay(DailyNavigation.Today);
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
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(new FastingPage(diary)); }
        finally { opening = false; }
    }

    private async void FastingRunningRequested(object? sender, bool running)
    {
        if (opening || day != DailyNavigation.Today)
            return;
        FastingTimer.SetBusy(true);
        try
        {
            var plan = await Task.Run(() => diary.SetFastingRunning(running, DateTimeOffset.UtcNow, TimeZoneInfo.Local));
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
        try
        {
            if (ReferenceEquals(sender, StreakSummary) && displayedStreak is { } streak)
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
        finally
        {
            opening = false;
        }
    }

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

    private async void MedicationTrackerClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new MedicationTrackerPage(diary, day));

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

    private async void MealPlannerClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new MealPlanPage(diary, catalog, day, mainNavigation.SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void CopyDayClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(new CopyDayPage(diary, day)); }
        finally { opening = false; }
    }

    private async void ThemesClicked(object? sender, EventArgs e)
    {
        if (opening || Application.Current is not App app)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new ThemesPage(app));
        }
        finally
        {
            opening = false;
        }
    }

    private async void ImportBackupClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new BackupImportPage(diary, mainNavigation.SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void ExportBackupClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new BackupExportPage(diary));
        }
        finally
        {
            opening = false;
        }
    }

    private async void RestoreBackupClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new BackupRestorePage(diary, mainNavigation.SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void SavedMealsClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new SavedMealsPage(diary, day));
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
            await OpenFoodSearchAsync(meal);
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
