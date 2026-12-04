namespace CalorieContext.Mobile;

public partial class FoodSearchPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private bool opening;

    internal FoodSearchPage(DiaryStore diary, FoodCatalog catalog, DateOnly day)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        InitializeComponent();
    }

    private string Query => SearchBox.Text?.Trim() ?? string.Empty;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshResultsAsync();
    }

    private async void QueryChanged(object? sender, TextChangedEventArgs e) => await RefreshResultsAsync();

    private async Task RefreshResultsAsync()
    {
        var query = Query;
        try
        {
            var matches = await catalog.SearchAsync(query);
            if (query != Query)
                return;

            Results.ItemsSource = matches;
            SearchStatus.Text = "No foods match your search.";
            SearchStatus.IsVisible = matches.Count == 0;
        }
        catch (IOException)
        {
            SearchStatus.Text = "The food catalog could not load. You can still enter food manually.";
            SearchStatus.IsVisible = true;
        }
    }

    private async void FoodSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is CatalogFood food)
        {
            Results.SelectedItem = null;
            await OpenEntryAsync(food);
        }
    }

    private async void ManualFoodClicked(object? sender, EventArgs e) => await OpenEntryAsync(null);

    private async Task OpenEntryAsync(CatalogFood? food)
    {
        if (opening)
            return;

        opening = true;
        SearchBox.Unfocus();
        try
        {
            await Navigation.PushAsync(new EntryPage(diary, day, food));
        }
        finally
        {
            opening = false;
        }
    }
}
