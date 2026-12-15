using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class PantryRecipesPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private PantryRecipeMatch[] singles = [], batches = [];
    private DiaryDaySummary? plan;
    private bool fitsOnly;
    private bool fullBatch;
    private bool emptyPantry;
    private bool opening;
    private int loadVersion;

    internal PantryRecipesPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal = null,
        EntryDestination destination = EntryDestination.Diary)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        InitializeComponent();
        filter = All;
    }

    private Button filter;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++loadVersion;
        Results.ItemsSource = null;
        Options.IsVisible = false;
        Status.Text = "Checking your pantry…";
        try
        {
            var snapshot = await Task.Run(() =>
            {
                var (recipes, stock, projection) = diary.ReadPantryRecipes(DateOnly.FromDateTime(DateTime.Today),
                    destination == EntryDestination.Draft ? day : null);
                return (Singles: stock.Rank(recipes, false, projection), Batches: stock.Rank(recipes, true, projection),
                    stock.Empty, projection);
            });
            if (request != loadVersion)
                return;
            (singles, batches, emptyPantry, plan) = snapshot;
            PlanOptions.IsVisible = plan is not null;
            if (plan is not null)
            {
                PlanDate.Text = $"Draft for {day:ddd, MMM d}";
                string? balance = PlanMetric.Calories.BalanceText(plan.Calories);
                PlanBalance.Text = balance ?? (plan.Calories.HasTarget ? "Incomplete calorie data" : "No calorie target");
                Fits.IsVisible = balance is not null;
                fitsOnly &= Fits.IsVisible;
            }
            ShowMatches();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
            {
                Options.IsVisible = false;
                Status.Text = "Couldn’t load the pantry and recipes. Reopen this page to retry.";
            }
        }
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private void ShowMatches()
    {
        Options.IsVisible = singles.Length > 0;
        if (singles.Length == 0)
        {
            Status.Text = "No saved recipes yet. Tap New recipe to add ingredients and check them against your pantry.";
            return;
        }
        string query = Query.Text?.Trim() ?? "";
        var results = (fullBatch ? batches : singles).Where(item =>
            item.Recipe.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || item.Checks.Any(check => check.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        var matches = fitsOnly ? results.Where(item => item.Preview?.FitsCalories == true).ToArray() : results;
        Select(Single, !fullBatch);
        Select(Batch, fullBatch);
        Select(Fits, fitsOnly);
        All.Text = $"All ({matches.Length})";
        Ready.Text = $"Ready ({matches.Count(item => item.Ready)})";
        Almost.Text = $"1 short ({matches.Count(item => item.OneShort)})";
        Select(All, filter == All);
        Select(Ready, filter == Ready);
        Select(Almost, filter == Almost);
        var shown = matches.Where(item => filter == All || (filter == Ready ? item.Ready : item.OneShort)).ToArray();
        Results.ItemsSource = shown;
        Status.Text = results.Length == 0 ? "No recipes match your search."
            : matches.Length == 0 ? "No known portions fit. Change the portion or turn off Fits calories."
            : shown.Length == 0 ? "No recipes in this filter. Tap All to see the other recipes."
            : fitsOnly ? "Only known calorie amounts within your remaining target are shown."
            : emptyPantry ? "Your pantry is empty. Open a recipe to see what you need."
            : "Compared with current stock. Past best-before dates are excluded.";
    }

    private static void Select(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private void SearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (singles.Length > 0)
            ShowMatches();
    }

    private void PortionClicked(object? sender, EventArgs e)
    {
        Query.Unfocus();
        fullBatch = sender == Batch;
        ShowMatches();
    }

    private void FilterClicked(object? sender, EventArgs e)
    {
        Query.Unfocus();
        filter = (Button)sender!;
        ShowMatches();
    }

    private void FitsClicked(object? sender, EventArgs e)
    {
        Query.Unfocus();
        fitsOnly = !fitsOnly;
        ShowMatches();
    }

    private async void Selected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not PantryRecipeMatch match)
            return;
        Results.SelectedItem = null;
        await OpenAsync(() => new PantryRecipePage(diary, catalog, day, meal, destination, match));
    }

    private async void NewRecipeClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new RecipeEditorPage(diary, catalog));

    private async Task OpenAsync(Func<ContentPage> create)
    {
        if (opening)
            return;
        opening = true;
        Query.Unfocus();
        try { await Navigation.PushAsync(create()); }
        finally { opening = false; }
    }
}
