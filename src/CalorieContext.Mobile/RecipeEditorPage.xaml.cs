using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class RecipeEditorPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly Recipe? original;
    private readonly Recipe? scaleSource;
    private readonly RecipeReference? reference;
    private readonly Page? detailsPage;
    private readonly ObservableCollection<RecipeIngredient> ingredients;
    private Recipe? scaledRecipe;
    private Nutrition batch;
    private bool showBatch;
    private bool working;

    public bool CanEditIngredients => scaleSource is null;

    internal RecipeEditorPage(DiaryStore diary, FoodCatalog catalog, Recipe? original = null, Page? detailsPage = null,
        bool scaling = false, Recipe? imported = null)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.original = scaling ? null : original;
        scaleSource = scaling ? original ?? throw new ArgumentNullException(nameof(original)) : null;
        this.detailsPage = detailsPage;
        reference = (original ?? imported)?.Reference;
        ingredients = new((this.original ?? imported)?.Ingredients ?? []);
        batch = Recipe.Total(ingredients);
        InitializeComponent();
        BindableLayout.SetItemsSource(IngredientRows, ingredients);
        if (imported is not null)
        {
            Title = "Review recipe";
            RecipeName.Text = imported.Name;
            Servings.Text = imported.Servings.ToString(CultureInfo.CurrentCulture);
        }
        if (original is not null)
        {
            Title = scaling ? "Scale recipe" : "Edit recipe";
            RecipeName.Text = original.Name;
            string servings = original.Servings.ToString(CultureInfo.CurrentCulture);
            Servings.MaxLength = Math.Max(Servings.MaxLength, servings.Length);
            Servings.Text = servings;
            Weight.Text = original.CookedGrams?.ToString(CultureInfo.CurrentCulture);
            DeleteButton.IsVisible = !scaling;
        }
        Servings.TextChanged += YieldChanged;
        if (scaleSource is not null)
        {
            const string suffix = " (scaled)";
            if (scaleSource.Name.Length <= Recipe.MaxNameLength - suffix.Length)
                RecipeName.Text = scaleSource.Name + suffix;
            ServingsLabel.Text = "Servings in new batch";
            SemanticProperties.SetDescription(Servings, ServingsLabel.Text);
            WeightLabel.Text = "Cooked weight (g)";
            Weight.IsReadOnly = true;
            Weight.Placeholder = "—";
            SemanticProperties.SetDescription(Weight, "Scaled cooked batch weight in grams");
            AddIngredientButton.IsVisible = false;
            SaveButton.Text = "Save as new recipe";
            showBatch = true;
            UpdateScaledRecipe(scaleSource);
            return;
        }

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
        if (working || !CanEditIngredients)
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
        if (working || !CanEditIngredients || sender is not Button { CommandParameter: RecipeIngredient item })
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
        if (scaleSource is not null)
        {
            UpdateScaledRecipe(scaleSource);
            return;
        }
        ShowError(null);
        ShowPreview();
    }

    private void UpdateScaledRecipe(Recipe source)
    {
        bool validServings = TryReadServings(out double count);
        scaledRecipe = validServings ? source.ScaleToServings(count) : null;
        BindableLayout.SetItemsSource(IngredientRows, scaledRecipe?.Ingredients);
        batch = scaledRecipe?.BatchNutrition ?? default;
        Weight.Text = scaledRecipe?.CookedGrams is double grams ? NutritionFact.FormatNumber(grams) : null;
        SaveButton.IsEnabled = !working && scaledRecipe is not null;
        string error = validServings ? "That serving count is too large or too small for this recipe."
            : "Enter a number of servings greater than zero.";
        ShowError(scaledRecipe is null ? error : null);
        ShowPreview();
    }

    private void PreviewClicked(object? sender, EventArgs e)
    {
        showBatch = ReferenceEquals(sender, WholeBatch);
        ShowPreview();
    }

    private void ShowPreview()
    {
        Preview.IsVisible = CanEditIngredients ? ingredients.Count > 0 : scaledRecipe is not null;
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
        double? weight = scaledRecipe?.CookedGrams;
        if (CanEditIngredients && TryReadWeight(out double? enteredWeight))
            weight = enteredWeight;
        if (weight is double grams)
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
        bool valid = Nutrition.TryParseOptionalAmount(Servings.Text, (original ?? scaleSource)?.Servings, out var value) && value is > 0;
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
        if (scaleSource is not null)
        {
            if (scaledRecipe is { } scaled)
            {
                var copy = scaled with { Id = Guid.NewGuid().ToString("N"), Name = name };
                await WriteAsync(() => diary.SaveRecipe(copy, editing: false), "The new recipe could not be saved. Try again.");
            }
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

        var recipe = new Recipe(original?.Id ?? Guid.NewGuid().ToString("N"), name, count, weight, ingredients.ToArray())
        {
            Reference = reference
        };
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
            SaveButton.IsEnabled = CanEditIngredients || scaledRecipe is not null;
            DeleteButton.IsEnabled = true;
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
