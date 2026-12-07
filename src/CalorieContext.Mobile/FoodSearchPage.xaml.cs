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
    private IReadOnlyList<CustomFood> customFoods = [];
    private IReadOnlySet<FoodFavorite> favorites = new HashSet<FoodFavorite>();
    private bool recentUnavailable;
    private bool initialized;
    private FoodScope scope;
    private int searchVersion;
    private int appearanceVersion;
    private bool opening;
    private enum FoodScope { Recent, All, Favorites, Custom }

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
            var (recent, products, custom, starred) = await Task.Run(() =>
                (diary.ReadRecentFoods(), diary.ReadProducts(), diary.ReadCustomFoods(), diary.ReadFoodFavorites()));
            if (request != appearanceVersion)
                return;
            recentFoods = recent;
            savedProducts = products;
            customFoods = custom;
            favorites = starred;
            recentUnavailable = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != appearanceVersion)
                return;
            recentFoods = [];
            savedProducts = [];
            customFoods = [];
            favorites = new HashSet<FoodFavorite>();
            recentUnavailable = true;
        }
        if (!initialized)
        {
            SetScope(recentFoods.Count > 0 ? FoodScope.Recent : FoodScope.All);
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

    private async void RecentClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.Recent);

    private async void AllFoodsClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.All);

    private async void FavoritesClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.Favorites);

    private async void CustomClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.Custom);

    private async Task ChangeScopeAsync(FoodScope selected)
    {
        if (!initialized || scope == selected)
            return;

        SetScope(selected);
        Results.ItemsSource = null;
        await RefreshResultsAsync();
    }

    private void SetScope(FoodScope selected)
    {
        scope = selected;
        SetScopeButton(RecentButton, FoodScope.Recent, "Recent foods");
        SetScopeButton(AllFoodsButton, FoodScope.All, "All foods");
        SetScopeButton(FavoritesButton, FoodScope.Favorites, "Favorites");
        SetScopeButton(CustomButton, FoodScope.Custom, "Custom Foods");
        ManualButton.IsVisible = scope != FoodScope.Custom;
        CreateCustomButton.IsVisible = scope == FoodScope.Custom;
        SearchBox.Placeholder = scope switch
        {
            FoodScope.Recent => "Search recent foods",
            FoodScope.Favorites => "Search favorites",
            FoodScope.Custom => "Search Custom Foods",
            _ => "Search all foods"
        };
    }

    private void SetScopeButton(Button button, FoodScope selected, string label)
    {
        button.Style = (Style)Resources[scope == selected ? "SelectedFoodScope" : "FoodScope"];
        SemanticProperties.SetDescription(button, scope == selected ? label + ", selected" : label);
    }

    private async Task RefreshResultsAsync()
    {
        int request = ++searchVersion;
        var query = Query;
        if (scope == FoodScope.Recent)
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
        bool starred = scope == FoodScope.Favorites;
        var custom = customFoods.Where(food => FoodCatalog.MatchesWords(food.Name, searchWords)
            && (!starred || favorites.Contains(FoodFavorite.ForCustom(food.Id)))).Select(food => new FoodSearchResult(food));
        if (scope == FoodScope.Custom)
        {
            var results = custom.ToArray();
            string empty = recentUnavailable ? "Custom Foods could not load."
                : customFoods.Count == 0 ? "Create a custom food to use it again." : "No custom foods match your search.";
            ShowResults(results, results.Length == 0 ? empty : null);
            return;
        }

        var packages = savedProducts.Where(product => FoodCatalog.MatchesWords(product.Name, searchWords)
            && (!starred || favorites.Contains(FoodFavorite.ForProduct(product.Source, product.Barcode))))
            .Take(starred ? int.MaxValue : searchWords.Length == 0 ? 4 : 30).Select(product => new FoodSearchResult(product));
        var local = (starred ? custom : custom.Take(searchWords.Length == 0 ? 4 : 30)).Concat(packages).ToArray();
        try
        {
            var matches = starred ? await catalog.GetByIdsAsync(FavoriteCatalogIds()) : await catalog.SearchAsync(query);
            if (request == searchVersion)
            {
                var catalogMatches = starred ? matches.Where(food => FoodCatalog.MatchesWords(food.Name, searchWords)) : matches;
                var results = local.Concat(catalogMatches.Select(food => new FoodSearchResult(food)));
                var ordered = starred ? results.OrderBy(result => result.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
                    : results.ToArray();
                string empty = !starred ? "No foods match your search." : recentUnavailable ? "Favorites could not load."
                    : favorites.Count == 0 ? "Open a food and choose Add to Favorites." : "No favorites match your search.";
                ShowResults(ordered, ordered.Length == 0 ? empty : null);
            }
        }
        catch (IOException)
        {
            if (request == searchVersion)
                ShowResults(local, "The USDA catalog could not load. Your saved foods are still available.");
        }
    }

    private HashSet<int> FavoriteCatalogIds()
    {
        var ids = new HashSet<int>();
        foreach (var favorite in favorites)
            if (favorite.Source == FavoriteSource.Usda && int.TryParse(favorite.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                ids.Add(id);
        return ids;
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
            await OpenEntryAsync(result.Catalog, result.Recent, result.Product, result.Custom);
        }
    }

    private async void ManualFoodClicked(object? sender, EventArgs e) => await OpenEntryAsync(null);

    private async void CreateCustomClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new EntryPage(diary, Day, customEditor: true));

    private async void SavedMealsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SavedMealsPage(diary, Day, meal, destination));

    private async void BarcodeClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new BarcodePage(diary, Day, meal, destination));

    private Task OpenEntryAsync(CatalogFood? food, DiaryEntry? recent = null, SavedProduct? product = null, CustomFood? custom = null) =>
        OpenPageAsync(() => new EntryPage(diary, Day, food, recent: recent, meal: meal, product: product, destination: destination, custom: custom));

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
    CatalogFood? Catalog, DiaryEntry? Recent, SavedProduct? Product, CustomFood? Custom)
{
    internal FoodSearchResult(CatalogFood food) : this(food.Name, "Per 100 g",
        Nutrition.FormatCalories(food.Per100Grams.Calories), DiaryEntry.UsdaSource, food, null, null, null) { }

    internal FoodSearchResult(DiaryEntry entry) : this(entry.Name,
        entry.PortionDescription is string portion ? $"Last portion · {portion}" : "Last logged portion",
        entry.Energy, entry.SourceName ?? "Diary entry", null, entry, null, null) { }

    internal FoodSearchResult(SavedProduct product) : this(product.Name, product.Serving,
        product.Energy, product.SourceName, null, null, product, null) { }

    internal FoodSearchResult(CustomFood food) : this(food.Name, food.Serving,
        Nutrition.FormatCalories(food.PerServing.Calories), "Custom Foods", null, null, null, food) { }
}
