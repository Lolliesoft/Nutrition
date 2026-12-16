using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class RecipeLibraryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private int appearanceVersion;
    private bool opening;

    internal RecipeLibraryPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal, EntryDestination destination)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        InitializeComponent();
        string action = destination == EntryDestination.Draft ? "Draft for" : "Logging for";
        LogDate.Text = meal is null ? $"{action} {day:D}" : $"{meal} · {day:D}";
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++appearanceVersion;
        try
        {
            var recipes = await Task.Run(diary.ReadRecipes);
            if (request != appearanceVersion)
                return;
            Recipes.ItemsSource = recipes;
            ShowStatus(recipes.Count == 0 ? "Your saved recipes will appear here." : null);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == appearanceVersion)
            {
                Recipes.ItemsSource = null;
                ShowStatus("Recipes could not load. Reopen the library to try again.");
            }
        }
    }

    protected override void OnDisappearing()
    {
        appearanceVersion++;
        base.OnDisappearing();
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message;
        Status.IsVisible = message is not null;
    }

    private async void RecipeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is Recipe recipe)
        {
            Recipes.SelectedItem = null;
            await OpenAsync(() => new EntryPage(diary, day, meal: meal, destination: destination, recipe: recipe, recipeCatalog: catalog));
        }
    }

    private async void NewRecipeClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new RecipeEditorPage(diary, catalog));

    private async void ImportClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new RecipeImportPage(diary, catalog));

    private async void LeftoversClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new LeftoversPage(diary, day, meal, destination));

    private async void IdeasClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new KitchenPage(diary, catalog, day, dates: false));

    private async void PantryClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new PantryRecipesPage(diary, catalog, day, meal, destination));

    private async Task OpenAsync(Func<ContentPage> page)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(page()); }
        finally { opening = false; }
    }
}
