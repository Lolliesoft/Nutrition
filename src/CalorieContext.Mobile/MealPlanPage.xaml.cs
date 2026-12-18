using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MealPlanPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly Action<DateOnly> selectDiaryDay;
    private readonly Action<DateOnly> selectWeek;
    private DateOnly day;
    private MealPlan? plan;
    private PlanReview? review;
    private HealthAdvisorSettings advisor;
    private int loadVersion;
    private bool opening;
    private bool addingPlan;

    internal MealPlanPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, Action<DateOnly> selectDiaryDay,
        Action<DateOnly> selectWeek)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.selectDiaryDay = selectDiaryDay;
        this.selectWeek = selectWeek;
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
        SwapMessage.IsVisible = SwapMeal.IsVisible = false;
        ProjectionCard.IsVisible = DraftHeading.IsVisible = false;
        UpdateActions();
        ShowStatus("Loading plan…");

        try
        {
            var snapshot = await Task.Run(() =>
            {
                var result = diary.ReadReviewedPlan(selected);
                return (result.Plan, result.Settings, result.Review, Projection: result.Plan.Project());
            });
            if (request != loadVersion)
                return;

            plan = snapshot.Plan;
            SwapMessage.ShowPlan(diary, plan.Draft, LoadPlanAsync);
            SwapMeal.IsVisible = PlannedMeal.Groups(plan.Draft).Length > 0;
            BalanceDay.IsVisible = SwapMeal.IsVisible && selected >= DailyNavigation.Today;
            Grid.SetColumnSpan(PlanDay, BalanceDay.IsVisible ? 1 : 2);
            review = snapshot.Review;
            advisor = snapshot.Settings;
            AdvisorButton.IsVisible = plan.Draft.Count > 0;
            AdvisorButton.Text = review.Heading;
            AdvisorButton.SetDynamicResource(Button.TextColorProperty, review.Alerts.Count > 0 ? "HealthAlert" : "HealthInfo");
            ProjectionContext.Text = $"{FoodCount(plan.Draft.Count)} in draft · {FoodCount(plan.Logged.Count)} logged";
            Progress.Show(snapshot.Projection, projected: true);
            ProjectionCard.IsVisible = DraftHeading.IsVisible = true;
            DraftFoods.ItemsSource = plan.Draft;
            ShowStatus(plan.Draft.Count == 0 ? "Add foods to start this draft."
                : plan.Draft.Any(f => f.HasLeftover) ? "Reserved leftovers stay off your shopping list. Log the plan to use them." : null);
            UpdateActions();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("This plan could not load. Reopen the planner to try again.");
        }
    }

    private async void AdvisorClicked(object? sender, EventArgs e)
    {
        if (opening || addingPlan || plan == null || review == null)
            return;
        if (review.Report.Length > 0 && !await DisplayAlertAsync($"Projected · {day:ddd, MMM d}",
                "Logged + planned. Partial amounts include only reported values. Check each package for missing information.\n\n"
                + review.Report, "Edit checks", "Close"))
            return;
        await OpenPageAsync(() => new HealthAdvisorPage(diary, advisor));
    }

    private async void CalendarClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new DiaryCalendarPage(diary, day, SelectDay, CalendarMode.Plan));

    private async void CopyDayClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new ReusePlanPage(diary, day, false, SelectWeekAndDay));

    private void SelectWeekAndDay(DateOnly destination)
    {
        selectWeek(destination);
        SelectDay(destination);
    }

    private async void AddFoodClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new FoodSearchPage(diary, catalog, day, destination: EntryDestination.Draft));

    private async void SavedMealsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SavedMealsPage(diary, catalog, day, destination: EntryDestination.Draft));

    private async void LeftoversClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new LeftoversPage(diary, day, destination: EntryDestination.Draft, selectDay: SelectWeekAndDay));

    private async void TargetsClicked(object? sender, EventArgs e)
    {
        if (plan is { } current)
            await OpenPageAsync(() => new DailyTargetsPage(diary, diary.ReadProfileSettings()));
    }

    private async void SmartDayClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SmartPlanPage(diary, catalog, day));

    private async void BalanceClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new DailyBalancePage(diary, day));

    private async void IdeasClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new KitchenPage(diary, catalog, day, dates: false));

    private async void RecipesClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new PantryRecipesPage(diary, catalog, day, destination: EntryDestination.Draft));

    private async void CookDraftClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DiaryEntry entry } && entry.Day == day
            && entry.Nutrition.Details.RecipeId is string id)
            await OpenPageAsync(() => new CookRecipePage(diary, id, entry.Grams ?? entry.Quantity,
                entry.Grams.HasValue ? PortionUnit.Grams : PortionUnit.Servings));
    }

    private async void SwapMealClicked(object? sender, EventArgs e)
    {
        if (plan == null) return;
        var meals = PlannedMeal.Groups(plan.Draft);
        if (meals.Length > 0) await OpenPageAsync(() => new MealAlternativesPage(diary, meals, day));
    }

    private async void SwapClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DiaryEntry entry } && entry.Day == day && entry.CanSwap)
            await OpenPageAsync(() => new FoodSwapPage(diary, catalog, new(entry, EntryDestination.Draft)));
    }

    private async void EditDraftClicked(object? sender, EventArgs e)
    {
        if (opening || addingPlan || sender is not Button { CommandParameter: DiaryEntry entry } || entry.Day != day)
            return;
        if (entry.LeftoverId is not string id)
        {
            await OpenPageAsync(() => new EntryPage(diary, entry.Day, original: entry, destination: EntryDestination.Draft, recipeCatalog: catalog));
            return;
        }
        opening = true;
        try
        {
            var batch = await Task.Run(() => diary.ReadLeftover(id));
            if (!IsTopPage)
                return;
            if (batch is null)
            {
                await LoadPlanAsync();
                return;
            }
            await Navigation.PushAsync(new LeftoverPage(diary, batch, day, entry.Meal,
                destination: EntryDestination.Draft, editing: entry, selectDay: SelectWeekAndDay));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("Couldn’t open this batch. Reopen the plan to try again.");
        }
        finally { opening = false; }
    }

    private async void MoveDraftClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DiaryEntry entry } && entry.Day == day)
            await OpenPageAsync(() => new MoveMealDraftPage(diary, entry, SelectDay));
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
            string[] portions = current.Draft.Where(f => f.HasLeftover)
                .Select(f => $"{f.Name} · {f.PortionDescription}").ToArray();
            string note = portions.Length == 0 ? "" : "\n\nUse reserved leftovers\n" + string.Join("\n", portions)
                + "\nThis ends undo for those cooks. No raw ingredients will be deducted.";
            if (!await DisplayAlertAsync("Add plan to diary?",
                $"Add {FoodCount(current.Draft.Count)} to {selected:D} and clear this draft?{note}{review?.BeforeLogging}", "Add to diary", "Cancel"))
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
            await Navigation.PopToRootAsync();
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
        DateButton.IsEnabled = AddFoodButton.IsEnabled = SavedMealsButton.IsEnabled = LeftoversButton.IsEnabled = !addingPlan;
        AddPlanButton.IsEnabled = !addingPlan && plan is { Draft.Count: > 0 };
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
    }

    private static string FoodCount(int count) => count == 1 ? "1 food" : $"{count:N0} foods";
}
