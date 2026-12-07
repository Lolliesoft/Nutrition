using Microsoft.Data.Sqlite;
using System.Globalization;

namespace CalorieContext.Mobile;

public partial class FoodSearchPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly entryDay;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private readonly DailyNavigation? mainNavigation;
    private IReadOnlyList<DiaryEntry> recentFoods = [];
    private IReadOnlyList<SavedProduct> savedProducts = [];
    private bool recentUnavailable;
    private bool initialized;
    private bool showRecent;
    private int searchVersion;
    private int appearanceVersion;
    private bool opening;

    internal FoodSearchPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal = null,
        EntryDestination destination = EntryDestination.Diary, DailyNavigation? mainNavigation = null)
    {
        this.diary = diary;
        this.catalog = catalog;
        entryDay = day;
        this.meal = meal;
        this.destination = destination;
        this.mainNavigation = mainNavigation;
        InitializeComponent();
        if (mainNavigation is not null)
            Title = "Food";
        ShowLoggingContext();
    }

    private DateOnly Day => mainNavigation?.Day ?? entryDay;

    internal void ShowLoggingContext()
    {
        var day = Day;
        LoggingContext.Text = meal is not null ? $"{meal} · {day.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}"
            : day != DailyNavigation.Today ? day.ToString("D", CultureInfo.CurrentCulture) : null;
        if (destination == EntryDestination.Draft)
        {
            Title = "Add food to plan";
            LoggingContext.Text = $"Draft for {LoggingContext.Text ?? day.ToString("D", CultureInfo.CurrentCulture)}";
        }
        else if (mainNavigation is not null)
        {
            LoggingContext.Text = $"Logging for {day:D}";
        }
        LoggingContext.IsVisible = LoggingContext.Text is not null;
    }

    private string Query => SearchBox.Text?.Trim() ?? string.Empty;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ShowLoggingContext();
        int request = ++appearanceVersion;
        try
        {
            var (recent, products) = await Task.Run(() => (diary.ReadRecentFoods(), diary.ReadProducts()));
            if (request != appearanceVersion)
                return;
            recentFoods = recent;
            savedProducts = products;
            recentUnavailable = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != appearanceVersion)
                return;
            recentFoods = [];
            savedProducts = [];
            recentUnavailable = true;
        }
        if (!initialized)
        {
            SetScope(recentFoods.Count > 0);
            initialized = true;
        }
        await RefreshResultsAsync();
    }

    protected override void OnDisappearing()
    {
        appearanceVersion++;
        searchVersion++;
        base.OnDisappearing();
    }

    private async void QueryChanged(object? sender, TextChangedEventArgs e)
    {
        if (initialized)
            await RefreshResultsAsync();
    }

    private async void RecentClicked(object? sender, EventArgs e) => await ChangeScopeAsync(true);

    private async void AllFoodsClicked(object? sender, EventArgs e) => await ChangeScopeAsync(false);

    private async Task ChangeScopeAsync(bool recent)
    {
        if (!initialized || showRecent == recent)
            return;

        SetScope(recent);
        Results.ItemsSource = null;
        await RefreshResultsAsync();
    }

    private void SetScope(bool recent)
    {
        showRecent = recent;
        var selected = (Style)Resources["SelectedFoodScope"];
        var unselected = (Style)Resources["FoodScope"];
        RecentButton.Style = recent ? selected : unselected;
        AllFoodsButton.Style = recent ? unselected : selected;
        SemanticProperties.SetDescription(RecentButton, recent ? "Recent foods, selected" : "Recent foods");
        SemanticProperties.SetDescription(AllFoodsButton, recent ? "All foods" : "All foods, selected");
        SearchBox.Placeholder = recent ? "Search recent foods" : "Search all foods";
    }

    private async Task RefreshResultsAsync()
    {
        int request = ++searchVersion;
        var query = Query;
        if (showRecent)
        {
            var words = FoodCatalog.SearchWords(query);
            var results = recentFoods.Where(entry => FoodCatalog.MatchesWords(entry.Name, words))
                .Select(entry => new FoodSearchResult(entry)).ToArray();
            string empty = recentUnavailable ? "Recent foods could not load."
                : recentFoods.Count == 0 ? "Foods you log will appear here."
                : "No recent foods match. Try All foods.";
            ShowResults(results, results.Length == 0 ? empty : null);
            return;
        }

        var searchWords = FoodCatalog.SearchWords(query);
        var packages = savedProducts.Where(product => FoodCatalog.MatchesWords(product.Name, searchWords))
            .Take(searchWords.Length == 0 ? 4 : 30).Select(product => new FoodSearchResult(product)).ToArray();
        try
        {
            var matches = await catalog.SearchAsync(query);
            if (request == searchVersion)
            {
                var results = packages.Concat(matches.Select(food => new FoodSearchResult(food))).ToArray();
                ShowResults(results, results.Length == 0 ? "No foods match your search." : null);
            }
        }
        catch (IOException)
        {
            if (request == searchVersion)
                ShowResults(packages, "The USDA catalog could not load. You can use saved labels or enter food manually.");
        }
    }

    private void ShowResults(FoodSearchResult[] results, string? status)
    {
        Results.ItemsSource = results;
        SearchStatus.Text = status;
        SearchStatus.IsVisible = status is not null;
    }

    private async void FoodSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is FoodSearchResult result)
        {
            Results.SelectedItem = null;
            await OpenEntryAsync(result.Catalog, result.Recent, result.Product);
        }
    }

    private async void ManualFoodClicked(object? sender, EventArgs e) => await OpenEntryAsync(null);

    private async void SavedMealsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SavedMealsPage(diary, Day, meal, destination));

    private async void BarcodeClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new BarcodePage(diary, Day, meal, destination));

    private Task OpenEntryAsync(CatalogFood? food, DiaryEntry? recent = null, SavedProduct? product = null) =>
        OpenPageAsync(() => new EntryPage(diary, Day, food, recent: recent, meal: meal, product: product, destination: destination));

    private async Task OpenPageAsync(Func<ContentPage> createPage)
    {
        if (opening)
            return;

        opening = true;
        SearchBox.Unfocus();
        try
        {
            await Navigation.PushAsync(createPage());
        }
        finally
        {
            opening = false;
        }
    }
}

internal sealed record FoodSearchResult(string Name, string Portion, string Energy, string Source,
    CatalogFood? Catalog, DiaryEntry? Recent, SavedProduct? Product)
{
    internal FoodSearchResult(CatalogFood food) : this(food.Name, "Per 100 g",
        Nutrition.FormatCalories(food.Per100Grams.Calories), DiaryEntry.UsdaSource, food, null, null) { }

    internal FoodSearchResult(DiaryEntry entry) : this(entry.Name,
        entry.PortionDescription is string portion ? $"Last portion · {portion}" : "Last logged portion",
        entry.Energy, entry.SourceName ?? "Diary entry", null, entry, null) { }

    internal FoodSearchResult(SavedProduct product) : this(product.Name, product.Serving,
        product.Energy, product.SourceName, null, null, product) { }
}
