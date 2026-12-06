using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private bool opening;
    private int refreshVersion;
    private DateOnly day;
    private DateOnly? displayedDay;

    internal DiaryPage(DiaryStore diary, FoodCatalog catalog)
    {
        InitializeComponent();
        this.diary = diary;
        this.catalog = catalog;
        SelectDay(DateOnly.FromDateTime(DateTime.Today));
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshDiaryAsync();
    }

    private async Task RefreshDiaryAsync()
    {
        var selected = day;
        int request = ++refreshVersion;
        if (displayedDay != selected)
        {
            displayedDay = null;
            ShowDiary(null, "Loading diary…");
        }

        DiaryDaySummary? summary = null;
        string? status = null;
        try
        {
            summary = await Task.Run(() =>
            {
                var snapshot = diary.ReadDayWithTargets(selected);
                return DiaryDaySummary.Create(snapshot.Entries, snapshot.Targets);
            });
            if (summary.Calories.Logged.EntryCount == 0)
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

    private void ShowDiary(DiaryDaySummary? summary, string? status)
    {
        DiaryStatus.Text = status;
        DiaryStatus.IsVisible = status is not null;
        Progress.Show(summary);
        Meals.ItemsSource = summary?.Meals;
    }

    private void SelectDay(DateOnly selected)
    {
        day = selected;
        DateButton.Text = day.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture) + "  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose diary date, {day:D}");
    }

    private async void TodayClicked(object? sender, EventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (opening || today == day)
            return;
        SelectDay(today);
        await RefreshDiaryAsync();
    }

    private async void CalendarClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new DiaryCalendarPage(diary, day, SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void ProfileClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new ProfilePage(diary));
        }
        finally
        {
            opening = false;
        }
    }

    private async void TrendsClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new TrendsPage(diary, day, SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void MealPlannerClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new MealPlanPage(diary, catalog, day, SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void CheckInsClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(new CheckInPage(diary, day));
        }
        finally
        {
            opening = false;
        }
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
            await Navigation.PushAsync(new BackupImportPage(diary, SelectDay));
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
            await Navigation.PushAsync(new BackupRestorePage(diary, SelectDay));
        }
        finally
        {
            opening = false;
        }
    }

    private async void HealthAdvisorClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            var settings = diary.ReadHealthAdvisorSettings();
            await Navigation.PushAsync(new HealthAdvisorPage(diary, settings));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Health Advisor unavailable", "The settings could not be loaded. Try again.", "OK");
        }
        finally
        {
            opening = false;
        }
    }

    private async void AddFoodClicked(object? sender, EventArgs e) => await OpenFoodSearchAsync();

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
