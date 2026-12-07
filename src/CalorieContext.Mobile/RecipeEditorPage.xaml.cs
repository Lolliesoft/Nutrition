using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class RecipeEditorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly Recipe? original;
    private readonly Page? detailsPage;
    private readonly ObservableCollection<RecipeIngredient> ingredients;
    private Nutrition batch;
    private bool showBatch;
    private bool working;

    internal RecipeEditorPage(DiaryStore diary, FoodCatalog catalog, Recipe? original = null, Page? detailsPage = null)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.original = original;
        this.detailsPage = detailsPage;
        ingredients = new(original?.Ingredients ?? []);
        batch = Recipe.Total(ingredients);
        InitializeComponent();
        BindableLayout.SetItemsSource(IngredientRows, ingredients);
        if (original is not null)
        {
            Title = "Edit recipe";
            RecipeName.Text = original.Name;
            Servings.Text = original.Servings.ToString(CultureInfo.CurrentCulture);
            Weight.Text = original.CookedGrams?.ToString(CultureInfo.CurrentCulture);
            DeleteButton.IsVisible = true;
        }
        Servings.TextChanged += YieldChanged;
        Weight.TextChanged += YieldChanged;
        ingredients.CollectionChanged += (_, _) =>
        {
            batch = Recipe.Total(ingredients);
            ShowError(null);
            ShowPreview();
        };
        ShowPreview();
    }

    private async void AddIngredientClicked(object? sender, EventArgs e)
    {
        if (working)
            return;
        working = true;
        try
        {
            await Navigation.PushAsync(new FoodSearchPage(diary, catalog, DailyNavigation.Today, ingredientSelected: ingredients.Add));
        }
        finally { working = false; }
    }

    private async void IngredientClicked(object? sender, EventArgs e)
    {
        if (working || sender is not Button { CommandParameter: RecipeIngredient item })
            return;
        int index = 0;
        while (index < ingredients.Count && !ReferenceEquals(ingredients[index], item))
            index++;
        if (index == ingredients.Count)
            return;
        working = true;
        try
        {
            await Navigation.PushAsync(new RecipeIngredientPage(item, updated =>
            {
                if (updated is null)
                    ingredients.RemoveAt(index);
                else
                    ingredients[index] = updated;
            }, editing: true));
        }
        finally { working = false; }
    }

    private void YieldChanged(object? sender, TextChangedEventArgs e)
    {
        ShowError(null);
        ShowPreview();
    }

    private void PreviewClicked(object? sender, EventArgs e)
    {
        showBatch = ReferenceEquals(sender, WholeBatch);
        ShowPreview();
    }

    private void ShowPreview()
    {
        Preview.IsVisible = ingredients.Count > 0;
        if (!Preview.IsVisible)
            return;
        StyleOption(PerServing, !showBatch);
        StyleOption(WholeBatch, showBatch);
        bool validServings = TryReadServings(out double count);
        bool showFacts = showBatch || validServings;
        Facts.IsVisible = showFacts;
        PreviewHint.Text = showFacts ? "A dash means an amount is unavailable for at least one ingredient."
            : "Enter the number of servings to see Nutrition Facts per serving.";
        if (!showFacts)
            return;
        Nutrition nutrition = showBatch ? batch : batch.Scale(1 / count);
        string portion = showBatch ? "Whole batch" : "1 serving";
        if (TryReadWeight(out double? weight) && weight is double grams)
            portion += $" ({NutritionFact.FormatNumber(showBatch ? grams : grams / count)} g)";
        Facts.ShowPortion(portion, nutrition);

        static void StyleOption(Button button, bool selected)
        {
            button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
        }
    }

    private bool TryReadServings(out double count)
    {
        bool valid = Nutrition.TryParseOptionalAmount(Servings.Text, original?.Servings, out var value) && value is > 0;
        count = value.GetValueOrDefault();
        return valid;
    }

    private bool TryReadWeight(out double? weight) =>
        Nutrition.TryParseOptionalAmount(Weight.Text, original?.CookedGrams, out weight) && (weight is null or > 0);

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (working)
            return;
        string? name = RecipeName.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError("Enter a recipe name.");
            return;
        }
        if (!TryReadServings(out double count))
        {
            ShowError("Enter a number of servings greater than zero.");
            return;
        }
        if (!TryReadWeight(out double? weight))
        {
            ShowError("Enter a cooked weight greater than zero, or clear the field.");
            return;
        }
        if (ingredients.Count == 0)
        {
            ShowError("Add at least one ingredient.");
            return;
        }

        var recipe = new Recipe(original?.Id ?? Guid.NewGuid().ToString("N"), name, count, weight, ingredients.ToArray());
        await WriteAsync(() => diary.SaveRecipe(recipe, editing: original is not null), "The recipe could not be saved. Try again.");
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (working || original is null)
            return;
        if (await DisplayAlertAsync("Delete recipe?", original.Name, "Delete", "Cancel"))
            await WriteAsync(() => diary.DeleteRecipe(original), "The recipe could not be deleted. Try again.");
    }

    private async Task WriteAsync(Action write, string errorMessage)
    {
        if (working)
            return;
        working = true;
        SaveButton.IsEnabled = DeleteButton.IsEnabled = false;
        ShowError(null);
        try
        {
            await Task.Run(write);
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                return;
            if (detailsPage is not null)
                Navigation.RemovePage(detailsPage);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or ArgumentException)
        {
            ShowError(errorMessage);
        }
        finally
        {
            working = false;
            SaveButton.IsEnabled = DeleteButton.IsEnabled = true;
        }
    }

    private void ShowError(string? message)
    {
        Error.Text = message;
        Error.IsVisible = message is not null;
        if (message is not null)
            SemanticScreenReader.Default.Announce(message);
    }
}
