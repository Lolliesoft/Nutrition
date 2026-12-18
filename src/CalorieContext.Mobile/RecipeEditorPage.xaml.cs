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
    private readonly RecipeImportDraft? import;
    private readonly Page? detailsPage;
    private readonly ObservableCollection<RecipeIngredient> ingredients;
    private Recipe? scaledRecipe;
    private Nutrition batch;
    private bool showBatch;
    private bool working;
    private string category = "";
    private bool favorite;
    private RecipePhoto? photo;
    private bool photoChanged;
    private bool photoLoaded;
    private bool swapped;
    private (int Index, RecipeIngredient Before, bool PreviouslySwapped)? undo;

    public bool CanEditIngredients => scaleSource is null;

    private readonly ScanReview? scans;

    internal RecipeEditorPage(DiaryStore diary, FoodCatalog catalog, Recipe? original = null, Page? detailsPage = null,
        bool scaling = false, RecipeImportDraft? imported = null, ScanReview? scans = null)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.original = scaling ? null : original;
        scaleSource = scaling ? original ?? throw new ArgumentNullException(nameof(original)) : null;
        this.detailsPage = detailsPage;
        import = imported;
        this.scans = scans;
        reference = original?.Reference ?? imported?.Source;
        ingredients = new(this.original?.Ingredients ?? scans?.Ingredients ?? imported?.Edited ??
            imported?.Lines.Where(row => !row.Skipped).Select(row => row.Confirmed!).ToArray() ?? []);
        batch = Recipe.Total(ingredients);
        InitializeComponent();
        ProfileKeyboard.Attach(this, EditorScroll);
        var info = original?.Info ?? imported?.Info ?? RecipeInfo.Empty;
        category = info.Category;
        favorite = info.Favorite;
        Notes.Text = info.Notes;
        Directions.Text = info.Directions ?? reference?.Directions ?? "";
        photo = imported?.Photo;
        DisplayDetails();
        BindableLayout.SetItemsSource(IngredientRows, ingredients);
        if (scans != null)
        {
            Title = "Create recipe";
            Servings.Text = "1";
        }
        if (imported is not null)
        {
            Title = "Review recipe";
            RecipeName.Text = imported.Name;
            Servings.MaxLength = Math.Max(Servings.MaxLength, imported.Servings.Length);
            Servings.Text = imported.Servings;
            Weight.Text = imported.CookedWeight;
            DraftButton.IsVisible = true;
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
            VariationButton.IsVisible = !scaling;
            if (!scaling) SaveButton.Text = "Update recipe";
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
            undo = null;
            UndoPanel.IsVisible = false;
            batch = Recipe.Total(ingredients);
            ShowError(null);
            ShowPreview();
        };
        ShowPreview();
    }

    private RecipeInfo Details() => new(favorite, category, Notes.Text?.Trim() ?? "",
        (Directions.Text ?? "") == (reference?.Directions ?? "") ? null : Directions.Text?.Trim() ?? "");

    private void DisplayDetails()
    {
        Category.Text = category.Length == 0 ? "Choose category" : category;
        Star.Text = favorite ? "★" : "☆";
        SemanticProperties.SetDescription(Star, favorite ? "Remove from favorites" : "Add to favorites");
        PickPhoto.Text = photo is null ? "Add photo" : "Change photo";
        ClearPhoto.IsVisible = Cover.IsVisible = photo is not null;
        Cover.Source = photo is null ? null : AndroidFoodPhoto.Source(photo.Jpeg);
    }

    private void StarClicked(object? sender, EventArgs e)
    {
        favorite = !favorite;
        DisplayDetails();
    }

    private async void CategoryClicked(object? sender, EventArgs e)
    {
        if (working) return;
        working = true;
        try
        {
            var choices = await Task.Run(() => RecipeInfo.Choices(diary.ReadRecipes()));
            const string custom = "+ Custom category", clear = "No category";
            var selected = await DisplayActionSheetAsync("Category", "Cancel", null, [.. choices, custom, clear]);
            if (selected is null or "Cancel") return;
            if (selected == custom)
            {
                selected = (await DisplayPromptAsync("Custom category", "Choose a name for this group of recipes.",
                    "Use category", "Cancel", maxLength: 40))?.Trim();
                if (string.IsNullOrEmpty(selected)) return;
                if (selected is custom or clear or "Cancel" or "All categories" || selected.Any(char.IsControl))
                {
                    ShowError("Choose a different category name.");
                    return;
                }
            }
            category = selected == clear ? "" : choices.FirstOrDefault(c => c.Equals(selected, StringComparison.OrdinalIgnoreCase)) ?? selected;
            DisplayDetails();
        }
        catch (Exception e1) when (e1 is SqliteException or InvalidDataException) { ShowError("Couldn’t load categories."); }
        finally { working = false; }
    }

    private async void MoreClicked(object? sender, EventArgs e)
    {
        if (working) return;
        if (!photoLoaded && (original ?? scaleSource) is { } saved)
        {
            working = true;
            try
            {
                photo = await Task.Run(() => diary.ReadRecipePhoto(saved.Id));
                photoLoaded = true;
                DisplayDetails();
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                ShowError("Couldn’t open this recipe photo.");
            }
            finally { working = false; }
        }
        Extras.IsVisible = !Extras.IsVisible;
        More.Text = Extras.IsVisible ? "Photo, directions & notes  ▴" : "Photo, directions & notes  ▾";
    }

    private async void PhotoClicked(object? sender, EventArgs e)
    {
        if (working) return;
        working = true;
        try
        {
            const string take = "Take photo", choose = "Choose photo";
            string? action = await DisplayActionSheetAsync("Recipe photo", "Cancel", null, choose, take);
            if (action is not (choose or take)) return;
            if (await AndroidFoodPhoto.RecipeAsync(action == take) is { } image)
            {
                photo = image;
                photoChanged = true;
                ShowError(null);
                DisplayDetails();
            }
        }
        catch (Exception error) when (error is PermissionException or UnauthorizedAccessException or IOException or
            InvalidDataException or InvalidOperationException or ArgumentException or Java.Lang.Exception)
        {
            ShowError("Couldn’t open that photo. Check camera access or choose another image.");
        }
        finally { working = false; }
    }

    private void RemovePhoto(object? sender, EventArgs e)
    {
        photo = null;
        photoChanged = true;
        DisplayDetails();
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

    private async void IngredientClicked(object? sender, EventArgs e) => await OpenIngredientAsync(sender, false);
    private async void SwapIngredientClicked(object? sender, EventArgs e) => await OpenIngredientAsync(sender, true);

    private async Task OpenIngredientAsync(object? sender, bool swap)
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
            if (swap)
            {
                if (!TryReadServings(out double servings) || !double.IsFinite(1 / servings))
                {
                    ShowError("Enter servings in the batch to compare ingredients.");
                    Servings.Focus();
                    return;
                }
                var snapshot = new RecipeSwapBatch(ingredients.ToArray(), index, servings, original?.Id);
                await Navigation.PushAsync(new FoodSwapPage(diary, catalog, snapshot.Target(DailyNavigation.Today),
                    replaceIngredient: replacement =>
                    {
                        if (working || !TryReadServings(out double current) || !snapshot.CanReplace(ingredients, current))
                            return false;
                        ingredients[index] = replacement;
                        undo = (index, item, swapped);
                        swapped = true;
                        UndoText.Text = $"Swapped in {replacement.Name}";
                        UndoPanel.IsVisible = true;
                        return true;
                    }));
                return;
            }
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

    private void UndoSwapClicked(object? sender, EventArgs e)
    {
        if (working || undo is not { } change) return;
        ingredients[change.Index] = change.Before;
        swapped = change.PreviouslySwapped;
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
        Coverage.Text = RecipeCoverage.Describe(scaledRecipe?.Ingredients ?? ingredients, import?.Lines.Count(row => row.Skipped) ?? 0);
        CoveragePanel.IsVisible = !string.IsNullOrEmpty(Coverage.Text);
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
                var copy = scaled with { Id = Guid.NewGuid().ToString("N"), Name = name, Info = Details() };
                var cover = photo;
                bool copyPhoto = !photoChanged && !photoLoaded;
                await WriteAsync(() => diary.SaveRecipe(copy, editing: false,
                    photo: copyPhoto ? diary.ReadRecipePhoto(scaled.Id) : cover), "The new recipe could not be saved. Try again.");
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
            Reference = reference, Info = Details()
        };
        bool variation = sender == VariationButton && original != null;
        if (variation || swapped)
        {
            working = true;
            EditorScroll.IsEnabled = VariationButton.IsEnabled = SaveButton.IsEnabled = false;
            try
            {
                if (variation)
                {
                    const string suffix = " (variation)";
                    string suggestion = name;
                    if (name.Equals(original!.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                        suggestion = name.Length + suffix.Length <= Recipe.MaxNameLength ? name + suffix : "";
                    var entered = await DisplayPromptAsync("Save as new recipe", "The original recipe will stay unchanged.",
                        "Continue", "Cancel", placeholder: "New recipe name", maxLength: Recipe.MaxNameLength, initialValue: suggestion);
                    if (entered == null) return;
                    if (string.IsNullOrWhiteSpace(entered) || entered.Trim().Equals(original.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        ShowError("Give the variation a name different from the original.");
                        return;
                    }
                    recipe = recipe.AsVariation(entered);
                }
                var review = await Task.Run(() => diary.ReviewRecipe(recipe, original?.Id));
                string summary = $"{recipe.Name}\n{recipe.Yield} · {recipe.EnergyPerServing}";
                if (recipe.CookedGrams != null && swapped)
                    summary += "\nCheck that the cooked weight still fits this batch.";
                if (review.Report.Length > 0)
                    summary += "\n\nHealth Advisor · One serving\n" + review.Report;
                string action = variation ? "Save as new" : original == null ? "Save recipe" : "Update recipe";
                if (!await DisplayAlertAsync("Review recipe", summary, action, "Cancel")) return;
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                ShowError("Couldn’t review the recipe. Try again.");
                return;
            }
            finally
            {
                working = false;
                EditorScroll.IsEnabled = VariationButton.IsEnabled = SaveButton.IsEnabled = true;
            }
        }
        var image = original is null || photoChanged ? photo : null;
        bool removePhoto = photoChanged && image is null;
        await WriteAsync(() => diary.SaveRecipe(recipe, editing: original is not null && !variation, import: import,
            photo: image, removePhoto: removePhoto, scans: scans, source: original),
            "Couldn’t save this recipe. Check for other changes and try again.");
    }

    private async void DraftClicked(object? sender, EventArgs e)
    {
        if (working || import is null) return;
        var draft = import with
        {
            Name = RecipeName.Text?.Trim() ?? "",
            Servings = Servings.Text?.Trim() ?? "",
            CookedWeight = Weight.Text?.Trim() ?? "",
            Edited = ingredients.ToArray(), Info = Details(), Photo = photo
        };
        await WriteAsync(() => diary.SaveRecipeDraft(draft), "The draft could not be saved. Check the ingredients and try again.");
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
        VariationButton.IsEnabled = SaveButton.IsEnabled = DraftButton.IsEnabled = DeleteButton.IsEnabled = false;
        ShowError(null);
        try
        {
            await Task.Run(write);
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                return;
            if (scans != null)
            {
                await DisplayAlertAsync("Recipe saved", "Find it in Recipes. No foods were logged.", "Done");
                await Navigation.PopToRootAsync();
                return;
            }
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
            VariationButton.IsEnabled = DraftButton.IsEnabled = DeleteButton.IsEnabled = true;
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
