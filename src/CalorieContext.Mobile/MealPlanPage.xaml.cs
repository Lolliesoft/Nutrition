using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MealPlanPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly Action<DateOnly> selectDiaryDay;
    private DateOnly day;
    private MealPlan? plan;
    private int loadVersion;
    private bool opening;
    private bool addingPlan;

    internal MealPlanPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, Action<DateOnly> selectDiaryDay)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.selectDiaryDay = selectDiaryDay;
        InitializeComponent();
        SelectDay(day);
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadPlanAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private void SelectDay(DateOnly selected)
    {
        day = selected;
        DateButton.Text = day.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture) + "  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose plan date, {day:D}");
    }

    private async Task LoadPlanAsync()
    {
        var selected = day;
        int request = ++loadVersion;
        plan = null;
        DraftFoods.ItemsSource = null;
        ProjectionCard.IsVisible = DraftHeading.IsVisible = false;
        UpdateActions();
        ShowStatus("Loading plan…");

        try
        {
            var snapshot = await Task.Run(() =>
            {
                var mealPlan = diary.ReadMealPlan(selected);
                return (Plan: mealPlan, Projection: DiaryDaySummary.Create(mealPlan.ProjectedEntries(), mealPlan.Targets));
            });
            if (request != loadVersion)
                return;

            plan = snapshot.Plan;
            ProjectionContext.Text = $"{FoodCount(plan.Draft.Count)} in draft · {FoodCount(plan.Logged.Count)} logged";
            Progress.Show(snapshot.Projection, projected: true);
            ProjectionCard.IsVisible = DraftHeading.IsVisible = true;
            DraftFoods.ItemsSource = plan.Draft;
            ShowStatus(plan.Draft.Count == 0 ? "Add foods to start this draft." : null);
            UpdateActions();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("This plan could not load. Reopen the planner to try again.");
        }
    }

    private async void CalendarClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new DiaryCalendarPage(diary, day, SelectDay, EntryDestination.Draft));

    private async void AddFoodClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new FoodSearchPage(diary, catalog, day, destination: EntryDestination.Draft));

    private async void SavedMealsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SavedMealsPage(diary, day, destination: EntryDestination.Draft));

    private async void EditDraftClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DiaryEntry entry } && entry.Day == day)
            await OpenPageAsync(() => new EntryPage(diary, entry.Day, original: entry, destination: EntryDestination.Draft));
    }

    private async Task OpenPageAsync(Func<ContentPage> createPage)
    {
        if (opening || addingPlan)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(createPage());
        }
        finally
        {
            opening = false;
        }
    }

    private async void AddPlanClicked(object? sender, EventArgs e)
    {
        if (opening || addingPlan || plan is not { Draft.Count: > 0 } current)
            return;
        addingPlan = true;
        UpdateActions();
        var selected = day;
        try
        {
            if (!await DisplayAlertAsync("Add plan to diary?",
                $"Add {FoodCount(current.Draft.Count)} to {selected:D} and clear this draft?", "Add to diary", "Cancel"))
                return;

            int added = await Task.Run(() => diary.AddPlanToDiary(selected, current.Draft));
            if (!IsTopPage)
                return;
            if (added == 0)
            {
                await LoadPlanAsync();
                return;
            }

            plan = null;
            selectDiaryDay(selected);
            await Navigation.PopAsync();
        }
        catch (InvalidOperationException error)
        {
            if (IsTopPage)
            {
                await LoadPlanAsync();
                ShowStatus(error.Message);
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsTopPage)
                ShowStatus("The plan could not be added. Try again.");
        }
        finally
        {
            addingPlan = false;
            UpdateActions();
        }
    }

    private void UpdateActions()
    {
        DateButton.IsEnabled = AddFoodButton.IsEnabled = SavedMealsButton.IsEnabled = !addingPlan;
        AddPlanButton.IsEnabled = !addingPlan && plan is { Draft.Count: > 0 };
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
    }

    private static string FoodCount(int count) => count == 1 ? "1 food" : $"{count:N0} foods";
}
