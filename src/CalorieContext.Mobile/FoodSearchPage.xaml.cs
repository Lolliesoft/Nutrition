using Microsoft.Data.Sqlite;
using System.Globalization;

namespace CalorieContext.Mobile;

public partial class FoodSearchPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private IReadOnlyList<DiaryEntry> recentFoods = [];
    private bool recentUnavailable;
    private bool initialized;
    private bool showRecent;
    private int searchVersion;
    private bool opening;

    internal FoodSearchPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal = null,
        EntryDestination destination = EntryDestination.Diary)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        InitializeComponent();
        LoggingContext.Text = meal is not null ? $"{meal} · {day.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}"
            : day != DateOnly.FromDateTime(DateTime.Today) ? day.ToString("D", CultureInfo.CurrentCulture) : null;
        if (destination == EntryDestination.Draft)
        {
            Title = "Add food to plan";
            LoggingContext.Text = $"Draft for {LoggingContext.Text ?? day.ToString("D", CultureInfo.CurrentCulture)}";
        }
        LoggingContext.IsVisible = LoggingContext.Text is not null;
    }

    private string Query => SearchBox.Text?.Trim() ?? string.Empty;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!initialized)
        {
            try
            {
                recentFoods = diary.ReadRecentFoods();
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                recentUnavailable = true;
            }
            SetScope(recentFoods.Count > 0);
            initialized = true;
        }
        await RefreshResultsAsync();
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

        try
        {
            var matches = await catalog.SearchAsync(query);
            if (request == searchVersion)
                ShowResults(matches.Select(food => new FoodSearchResult(food)).ToArray(),
                    matches.Count == 0 ? "No foods match your search." : "USDA FoodData Central");
        }
        catch (IOException)
        {
            if (request == searchVersion)
                ShowResults([], "The food catalog could not load. You can still enter food manually.");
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
            await OpenEntryAsync(result.Catalog, result.Recent);
        }
    }

    private async void ManualFoodClicked(object? sender, EventArgs e) => await OpenEntryAsync(null);

    private async void SavedMealsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SavedMealsPage(diary, day, meal, destination));

    private async void BarcodeClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new BarcodePage(diary, day, meal, destination));

    private Task OpenEntryAsync(CatalogFood? food, DiaryEntry? recent = null) =>
        OpenPageAsync(() => new EntryPage(diary, day, food, recent: recent, meal: meal, destination: destination));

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

internal sealed record FoodSearchResult(string Name, string Portion, string Energy, CatalogFood? Catalog, DiaryEntry? Recent)
{
    internal FoodSearchResult(CatalogFood food) : this(food.Name, "Per 100 g",
        Nutrition.FormatCalories(food.Per100Grams.Calories), food, null) { }

    internal FoodSearchResult(DiaryEntry entry) : this(entry.Name,
        entry.PortionDescription is string portion ? $"Last portion · {portion}" : "Last logged portion",
        entry.Energy, null, entry) { }
}
