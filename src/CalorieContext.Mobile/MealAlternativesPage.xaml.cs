using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MealAlternativesPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly PlannedMeal[] meals;
    private readonly SwapGoal[] goals = [SwapGoal.All[^1], .. SwapGoal.All[..^1]];
    private MealSwapMenu? menu;
    private MealAlternative[] results = [];
    private double[] counts = [];
    private CancellationTokenSource? loading;
    private bool opening, updating;

    internal MealAlternativesPage(DiaryStore diary, PlannedMeal[] meals, DateOnly focused)
    {
        this.diary = diary;
        this.meals = meals;
        InitializeComponent();
        foreach (var meal in meals) Meal.Items.Add(meal.Heading);
        Meal.SelectedIndex = Math.Max(0, Array.FindIndex(meals, m => m.Day == focused));
        foreach (var goal in goals) Goal.Items.Add(goal.Title);
        Goal.SelectedIndex = 0;
        SourceFilter.ItemsSource = new[] { "All sources", "Recipes", "Saved meals", "In pantry" };
        SourceFilter.SelectedIndex = 0;
        Meal.SelectedIndexChanged += async (_, _) => await LoadAsync(true);
        Goal.SelectedIndexChanged += SettingsChanged;
        Servings.SelectedIndexChanged += SettingsChanged;
        SourceFilter.SelectedIndexChanged += (_, _) => Filter();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (menu == null) await LoadAsync(true);
    }

    protected override void OnDisappearing()
    {
        loading?.Cancel();
        base.OnDisappearing();
    }

    private async void SettingsChanged(object? sender, EventArgs args)
    {
        if (!updating && menu != null) await LoadAsync(false);
    }

    private async Task LoadAsync(bool reload)
    {
        if (Meal.SelectedIndex < 0 || Goal.SelectedIndex < 0) return;
        loading?.Cancel();
        using var request = new CancellationTokenSource();
        loading = request;
        var token = request.Token;
        var selected = meals[Meal.SelectedIndex];
        Foods.Text = selected.Summary;
        var total = selected.Total;
        Energy.Text = $"{Nutrition.FormatCalories(total.Calories)}  ·  Protein {Nutrition.FormatGrams(total.Protein)}";
        results = [];
        Results.ItemsSource = null;
        Spinner.IsVisible = Spinner.IsRunning = true;
        Status.Text = "Checking meals on this device…";
        try
        {
            if (reload)
            {
                menu = null;
                var today = DailyNavigation.Today;
                var snapshot = await Task.Run(() => diary.ReadMealSwapMenu(selected, today), token);
                if (token.IsCancellationRequested) return;
                if (snapshot == null)
                {
                    Status.Text = "This meal changed. Reopen the planner to review it.";
                    return;
                }
                menu = snapshot;
                updating = true;
                counts = Enumerable.Range(1, 20).Select(n => n * 0.5).Append(snapshot.InitialServings)
                    .Append(0.25).Append(0.75).Distinct().Order().ToArray();
                Servings.ItemsSource = counts.Select(n => n.ToString("0.####")).ToArray();
                Servings.SelectedIndex = Array.IndexOf(counts, snapshot.InitialServings);
                updating = false;
            }
            if (menu is not { } source || Servings.SelectedIndex < 0) return;
            var count = counts[Servings.SelectedIndex];
            var goal = goals[Goal.SelectedIndex];
            var options = await Task.Run(() => source.Rank(goal, count, token), token);
            if (token.IsCancellationRequested) return;
            results = options;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (!token.IsCancellationRequested) Status.Text = "Couldn’t load meals. Reopen the planner to try again.";
            return;
        }
        finally
        {
            if (loading == request)
            {
                loading = null;
                Spinner.IsVisible = Spinner.IsRunning = false;
            }
        }
        Filter();
    }

    private void SearchChanged(object? sender, TextChangedEventArgs e) => Filter();
    private void SearchPressed(object? sender, EventArgs e) => Query.Unfocus();

    private void Filter()
    {
        if (loading != null || menu == null) return;
        var text = Query.Text?.Trim() ?? "";
        var shown = results.Where(row => (SourceFilter.SelectedIndex switch
            {
                1 => row.Key.StartsWith("r:", StringComparison.Ordinal),
                2 => row.Key.StartsWith("m:", StringComparison.Ordinal),
                3 => row.Ready,
                _ => true
            }) && (row.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
                row.Ingredients.Any(f => f.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)))).ToArray();
        Results.ItemsSource = shown;
        Status.Text = shown.Length > 0 ? $"{shown.Length} {(shown.Length == 1 ? "alternative" : "alternatives")} · Tap to compare"
            : menu.Saved.Length + menu.Recipes.Count == 0 ? "Save a recipe or meal first to see alternatives."
            : Goal.SelectedIndex > 0 ? "No confirmed improvement. Try Compare portions or another source."
            : "No matches. Try another source, serving size or search.";
    }

    private async void RowTapped(object? sender, TappedEventArgs e) => await ReviewAsync(e.Parameter as MealAlternative);
    private async void ReviewClicked(object? sender, EventArgs e) =>
        await ReviewAsync((sender as Button)?.CommandParameter as MealAlternative);

    private async Task ReviewAsync(MealAlternative? choice)
    {
        if (opening || loading != null || menu == null || choice == null || !results.Contains(choice)) return;
        opening = true;
        try
        {
            Query.Unfocus();
            await Navigation.PushAsync(new MealSwapReviewPage(diary, this, menu, choice, goals[Goal.SelectedIndex],
                counts[Servings.SelectedIndex]));
        }
        finally { opening = false; }
    }
}
