using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class EntryPage : ContentPage
{
    private readonly DiaryStore diary;
    private GoalImpactPanel? dailyImpact;
    private readonly DateOnly day;
    private readonly CatalogFood? food;
    private readonly SavedProduct? product;
    private readonly Action<ScanPortion>? scanPortion;
    private readonly bool fromScanner;
    private readonly DiaryEntry[]? pendingScans;
    private readonly CustomFood? custom;
    private Recipe? recipe;
    private readonly FoodCatalog? recipeCatalog;
    private readonly Nutrition recipeBatch;
    private readonly ServingMeasurements servingMeasurements;
    private readonly bool recordedLibraryPortion;
    private PortionUnit portionUnit;
    private double? generatedPortionAmount;
    private readonly bool customEditor;
    private readonly FoodFavorite? favorite;
    private readonly ProblemFood? problemFood;
    private readonly DiaryEntry? original;
    private readonly DiaryEntry? source;
    private readonly EntryDestination destination;
    private readonly bool measured;
    private readonly bool savedServing;
    private readonly Uri? providerUri;
    private bool Planning => destination == EntryDestination.Draft;
    private bool IsLibraryPortion => product is not null || custom is not null || recordedLibraryPortion;
    private bool UsesServings => (recipe is not null || IsLibraryPortion || savedServing) && portionUnit == PortionUnit.Servings;
    private double? GramsPerServing => recipe?.GramsPerServing ?? servingMeasurements.Weight;
    private double? ServingAmount => product is not null || custom is not null ? 1 : source?.Quantity;
    private string PortionError => UsesServings ? "Enter a number of servings greater than zero." : "Enter a portion greater than zero grams.";
    private LoggedNutrient? loggedCalories;
    private readonly List<NutrientCheckView> dailyChecks = [];
    private NutrientCheckView? mealCarbCheck;
    private HealthAdvisorSettings advisor;
    private double? loggedSaturatedFat;
    private PackageLabelReview? displayedReview;
    private IReadOnlyList<DiaryEntry>? entriesForCarbCheck;
    private (double? Amount, bool IsValid) carbPortion;
    private bool RequiresCalories => source is null || source.Nutrition.Calories.HasValue;
    private bool saving;
    private bool isFavorite;
    private bool brandedSaved;
    private bool isProblemFood;

    internal EntryPage(DiaryStore diary, DateOnly day, CatalogFood? food = null, DiaryEntry? original = null,
        DiaryEntry? recent = null, string? meal = null, SavedProduct? product = null, EntryDestination destination = EntryDestination.Diary,
        CustomFood? custom = null, bool customEditor = false, Recipe? recipe = null, FoodCatalog? recipeCatalog = null,
        double? initialCatalogGrams = null, double initialRecipeServings = 1, double initialLabelServings = 1,
        Action<ScanPortion>? scanPortion = null, ScanMeal? scans = null, ScanPortion? editingScan = null,
        bool fromScanner = false, ScanDefaults? previousScan = null, RecipeIngredient? preferredPortion = null)
    {
        this.diary = diary;
        this.day = day;
        this.food = food;
        this.product = product;
        this.scanPortion = scanPortion;
        this.fromScanner = fromScanner;
        if (product == null || previousScan?.Matches(product) != true || editingScan != null) previousScan = null;
        pendingScans = scans?.Entries(editingScan);
        this.custom = custom;
        this.recipe = recipe;
        this.recipeCatalog = recipeCatalog;
        recipeBatch = recipe?.BatchNutrition ?? default;
        this.customEditor = customEditor;
        this.original = original;
        this.destination = destination;
        source = original ?? recent ?? (customEditor ? custom?.ForDiary(day, DiaryEntry.Meals[0], 1) : null);
        servingMeasurements = (custom?.PerServing.Details.ServingMeasurements
            ?? product?.Nutrition.Details.ServingMeasurements
            ?? source?.Nutrition.Details.ServingMeasurements).GetValueOrDefault();
        recordedLibraryPortion = !customEditor && custom is null && product is null && food is null && recipe is null
            && servingMeasurements.HasValues && source is { Serving.Length: > 0 }
            && (ServingMeasurements.PositiveAmount(source.Grams) is not null || ServingMeasurements.PositiveAmount(source.Quantity) is not null);
        portionUnit = recordedLibraryPortion && ServingMeasurements.PositiveAmount(source!.Grams) is not null
            ? PortionUnit.Grams : PortionUnit.Servings;
        if (editingScan != null) portionUnit = editingScan.Unit;
        else if (previousScan != null) portionUnit = previousScan.Unit;
        else if (preferredPortion != null) portionUnit = preferredPortion.Unit;
        bool savedGrams = (Planning ? source : recent)?.Grams is double grams && double.IsFinite(grams) && grams > 0;
        savedServing = (Planning || recent?.Nutrition.Details is { CustomFoodId: not null } or { RecipeId: not null }
            || source?.Nutrition.Details.ProductSource?.Source == ProductSource.UsdaBranded)
            && source is { Grams: null, Serving.Length: > 0, Quantity: double quantity }
            && double.IsFinite(quantity) && quantity > 0;
        measured = !customEditor && (recipe is not null || IsLibraryPortion || food is not null || savedGrams || savedServing);
        favorite = customEditor || original is not null ? null
            : custom is not null ? FoodFavorite.ForCustom(custom.Id)
            : product is not null ? product.Favorite
            : food is not null ? FoodFavorite.ForCatalog(food.Id)
            : FoodFavorite.ForEntry(recent);
        string? problemKey = recipe is not null ? ProblemFood.RecipeKey(recipe.Id)
            : favorite is FoodFavorite known ? ProblemFood.KeyFor(known) : ProblemFood.KeyFor(source);
        string? problemName = recipe?.Name ?? custom?.Name ?? product?.Name ?? food?.Name ?? source?.Name;
        if (!customEditor && problemKey is not null && ProblemFood.ValidKey(problemKey) &&
            problemName?.Trim() is { Length: > 0 and <= ProblemFood.MaxNameLength } name)
            problemFood = new(problemKey, name);
        InitializeComponent();

        CatalogSource.Text = recipe is not null ? recipe.Yield : custom is not null ? "Custom Foods"
            : product?.SourceName ?? source?.SourceName ?? food?.Source.Label();
        CatalogSource.IsVisible = CatalogSource.Text is not null;
        var provenance = product?.Provenance ?? source?.Nutrition.Details.ProductSource;
        providerUri = provenance switch
        {
            { Source: ProductSource.UsdaBranded, FdcId: int id and > 0 } => UsdaBrandedClient.SourceUri(id),
            { Source: ProductSource.OpenFoodFacts } when GlobalTradeItemNumber.Normalize(provenance.Barcode) is string barcode =>
                OpenFoodFactsClient.SourceUri(barcode),
            _ => null
        };
        ProviderSource.IsVisible = providerUri is not null;
        if (provenance is { Source: ProductSource.UsdaBranded })
        {
            ProductBrand.Text = provenance.OfflineEdition
                ? string.Join(" · ", new[] { provenance.Brand, $"FDC {provenance.FdcId}", provenance.Barcode }.OfType<string>())
                    + "\nOffline label · Check against your package."
                : provenance.Brand;
            ProductBrand.IsVisible = ProductBrand.Text is not null;
            PublishedServing.Text = provenance.ReportedServing is string serving ? $"Published serving · {serving}" : null;
            PublishedServing.IsVisible = PublishedServing.Text is not null;
            ProviderSource.Text = "Open USDA source";
            BrandedLibraryButton.IsVisible = product is not null;
        }
        Title = original is not null ? "Edit entry" : recipe is not null ? "Recipe details"
            : measured || recent is not null ? "Food details" : "Log food";
        string selectedMeal = original?.Meal ?? meal ?? recent?.Meal ?? DiaryEntry.Meals[0];
        DeleteButton.IsVisible = original is not null;
        if (original is null)
        {
            Grid.SetColumn(SaveButton, 0);
            Grid.SetColumnSpan(SaveButton, 2);
            if (measured || recent is not null)
                SaveButton.Text = "Add to diary";
        }
        if (Planning)
        {
            if (original is not null || source is null && !measured)
                Title = original is not null ? "Edit draft food" : "Plan food";
            DeleteButton.Text = "Remove";
            SaveButton.Text = original is null ? "Add to draft" : "Save draft food";
        }

        if (customEditor)
        {
            Title = custom is null ? "Create custom food" : "Edit custom food";
            MealFields.IsVisible = false;
            CaloriePreview.IsVisible = false;
            DeleteButton.Text = "Delete food";
            DeleteButton.IsVisible = custom is not null;
            if (custom is not null)
            {
                Grid.SetColumn(SaveButton, 1);
                Grid.SetColumnSpan(SaveButton, 1);
            }
            SaveButton.Text = "Save custom food";
            if (scanPortion != null)
            {
                Title = "Enter food";
                SaveButton.Text = "Add to meal";
            }
        }
        else
        {
            LoadDiaryContext(selectedMeal);
            EditCustomButton.IsVisible = custom is not null;
            EditRecipeButton.IsVisible = ScaleRecipeButton.IsVisible = recipe is not null && recipeCatalog is not null;
            CookRecipeButton.IsVisible = PlanRecipeButton.IsVisible = recipe is not null;
            RecipeSourceButton.IsVisible = recipe?.Reference is not null;
            if (recipe is not null) ShowRecipe(recipe);
        }

        if (measured)
        {
            CatalogFields.IsVisible = true;
            Facts.IsVisible = true;
            FoodName.Text = recipe?.Name ?? custom?.Name ?? product?.Name ?? food?.Name ?? source!.Name;
            Portion.AutomationId = recipe is not null ? "RecipePortionAmount" : product is not null ? "ProductServings"
                : UsesServings ? "PortionServings" : "PortionGrams";
            ConfigurePortionOptions();
            ConfigurePortionInput();
            generatedPortionAmount = editingScan != null ? editingScan.Amount
                : preferredPortion != null ? preferredPortion.Amount
                : previousScan != null ? previousScan.Amount
                : recipe is not null ? initialRecipeServings
                : custom != null || product != null ? initialLabelServings
                : UsesServings ? ServingAmount : source?.Grams ?? initialCatalogGrams ?? 100;
            if (scanPortion != null)
            {
                Title = "Scanned portion";
                SaveButton.Text = editingScan == null ? "Add to meal" : "Update portion";
                MealPicker.IsEnabled = false;
                ProjectionCaption.Text = "With this meal";
            }
            SetAmount(Portion, generatedPortionAmount);
            Portion.TextChanged += (_, _) => UpdateMeasuredPortion();
            UpdateMeasuredPortion();
        }
        else
        {
            ManualFields.IsVisible = true;
            SaveToLibraryRow.IsVisible = !customEditor && !Planning && source is null;
            ExtraNutrition.IsVisible = customEditor || SaveToLibraryRow.IsVisible;
            if (ExtraNutrition.IsVisible)
            {
                ExtraNutrition.Load(source?.Nutrition ?? default, "CustomFood");
                ServingMeasurementsFields.Load(servingMeasurements, "CustomFood");
                ServingMeasurementsFields.IsVisible = customEditor;
                SaveToLibrary.Toggled += (_, e) => ServingMeasurementsFields.IsVisible = e.Value;
                LabelScan.Connect(this, ServingInput, ServingMeasurementsFields, ExtraNutrition, () => saving,
                    (nameof(Nutrition.Calories), CaloriesInput), (nameof(Nutrition.Protein), ProteinInput),
                    (nameof(Nutrition.Carbs), CarbsInput), (nameof(Nutrition.Fat), FatInput));
                LabelScan.IsVisible = true;
            }
            Grid.SetColumn(MealFields, 0);
            Grid.SetColumnSpan(MealFields, 2);
            FoodHeading.IsVisible = !customEditor && source is not null;
            if (source is not null)
            {
                NameInput.MaxLength = Math.Max(NameInput.MaxLength, source.Name.Length);
                FoodName.Text = source.Name;
                Facts.IsVisible = !customEditor;
                if (!customEditor)
                    Facts.ShowPortion(source.PortionDescription, source.Nutrition, previouslyLogged: !Planning || original is null);
            }
            if (customEditor)
            {
                CaloriesLabel.Text = RequiresCalories ? "Calories per serving (kcal)" : "Calories per serving (kcal, optional)";
                SemanticProperties.SetDescription(CaloriesInput, CaloriesLabel.Text);
            }
            else if (!RequiresCalories)
            {
                CaloriesLabel.Text = "Calories for this portion (kcal, optional)";
                SemanticProperties.SetDescription(CaloriesInput, "Calories for this portion in kilocalories, optional");
            }
            NameInput.Text = source?.Name;
            ServingInput.MaxLength = Math.Max(ServingInput.MaxLength, source?.PortionDescription?.Length ?? 0);
            ServingInput.Text = source?.PortionDescription;
            SetAmount(CaloriesInput, source?.Nutrition.Calories);
            SetAmount(ProteinInput, source?.Nutrition.Protein);
            SetAmount(CarbsInput, source?.Nutrition.Carbs);
            SetAmount(FatInput, source?.Nutrition.Fat);
            ExtraNutrition.AttachKeyboard(this, FoodScroll, NameInput, ServingInput, ServingMeasurementsFields,
                CaloriesInput, ProteinInput, CarbsInput, FatInput);
            CaloriesInput.TextChanged += (_, _) => UpdateManualCaloriePreview();
            UpdateManualCaloriePreview();
            if (dailyImpact != null || dailyChecks.Count > 0 || advisor.Care.Conditions != CareCondition.None || advisor.Care.Safety.Enabled || advisor.Labels.Enabled)
            {
                foreach (var input in new[] { NameInput, ProteinInput, CaloriesInput, CarbsInput, FatInput })
                    input.TextChanged += (_, _) => UpdateManualNutrientChecks();
                ExtraNutrition.AmountsChanged += (_, _) => UpdateManualNutrientChecks();
                UpdateManualNutrientChecks();
            }
            if (mealCarbCheck is not null)
            {
                CarbsInput.TextChanged += (_, _) => UpdateManualMealCarbPortion();
                UpdateManualMealCarbPortion();
            }
        }
        if (mealCarbCheck is not null)
            MealPicker.SelectedIndexChanged += (_, _) => UpdateMealCarbCheck();
        SwapFood.IsVisible = original is { HasLeftover: false } && recipeCatalog != null;
        if (!Planning && !customEditor && original is { Id: > 0 })
        {
            CorrectionActions.IsVisible = true;
            int mask = original.Nutrition.Details.Corrections;
            CorrectionMarker.IsVisible = mask != 0;
            CorrectionMarker.Text = "User corrected · " + NutritionField.CorrectedNames(mask);
        }
        if (SwapFood.IsVisible || CorrectionActions.IsVisible)
        {
            foreach (var input in new[] { Portion, NameInput, ServingInput, ProteinInput, CaloriesInput, CarbsInput, FatInput })
                input.TextChanged += (_, _) => entryChanged = true;
            MealPicker.SelectedIndexChanged += (_, _) => entryChanged = true;
        }
    }

    private bool entryChanged;

    private async void CorrectClicked(object? sender, EventArgs e)
    {
        if (saving || original == null) return;
        saving = true;
        try
        {
            if (entryChanged && !await DisplayAlertAsync("Use saved portion?",
                "Opening nutrient corrections will discard unsaved edits to this entry.", "Continue", "Cancel")) return;
            await Navigation.PushAsync(new NutrientCorrectionPage(diary, original.Id));
            Navigation.RemovePage(this); // Do not leave an outdated editor behind the correction.
        }
        finally { saving = false; }
    }

    private async void SwapClicked(object? sender, EventArgs e)
    {
        if (saving || recipeCatalog == null || original == null) return;
        saving = true;
        try
        {
            if (entryChanged && !await DisplayAlertAsync("Use saved portion?",
                "The comparison uses the saved entry. Applying a swap will discard unsaved edits.", "Continue", "Cancel")) return;
            await Navigation.PushAsync(new FoodSwapPage(diary, recipeCatalog, new(original, destination), this));
        }
        finally { saving = false; }
    }

    internal Task StartLabelScanAsync() => LabelScan.ScanAsync();

    protected override void OnAppearing()
    {
        base.OnAppearing();
        StartTrackingFooterInsets();
        LoadProblemFood();
        LoadFavorite();
    }

    private void LoadFavorite()
    {
        if (favorite is not { } selection)
            return;
        try
        {
            var state = diary.ReadFavoriteState(selection);
            isFavorite = state == true;
            FavoriteButton.IsVisible = state is not null;
            ReviewBarcodeButton.IsVisible = state.HasValue && product?.Barcode is not null && scanPortion == null;
            ShowFavorite();
            if (product?.Source == ProductSource.UsdaBranded)
            {
                brandedSaved = state.HasValue;
                BrandedLibraryButton.Text = brandedSaved ? "Remove from Foods" : "Save to Foods";
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            FavoriteButton.IsVisible = false;
        }
    }

    private async void FavoriteClicked(object? sender, EventArgs e)
    {
        if (favorite is not { } selection)
            return;
        try
        {
            diary.SetFoodFavorite(selection, !isFavorite);
            isFavorite = !isFavorite;
            ShowFavorite();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Favorites", "This favorite could not be updated.", "OK");
        }
    }

    private void ShowFavorite() => FavoriteButton.Text = isFavorite ? "★ Remove from Favorites" : "☆ Add to Favorites";

    private void LoadProblemFood()
    {
        if (problemFood is not { } item)
            return;
        try
        {
            isProblemFood = diary.IsProblemFood(item.Key);
            ShowProblemFood();
            ProblemFoodButton.IsVisible = true;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ProblemFoodButton.IsVisible = false;
        }
    }

    private async void ProblemFoodClicked(object? sender, EventArgs e)
    {
        if (problemFood is not { } item || !ProblemFoodButton.IsEnabled)
            return;
        ProblemFoodButton.IsEnabled = false;
        bool mark = !isProblemFood;
        try
        {
            await Task.Run(() => diary.SetProblemFood(item, mark));
            isProblemFood = mark;
            ShowProblemFood();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or ArgumentException)
        {
            await DisplayAlertAsync("Problem Foods", "The food could not be updated. Try again.", "OK");
        }
        finally
        {
            ProblemFoodButton.IsEnabled = true;
        }
    }

    private void ShowProblemFood()
    {
        ProblemFoodButton.Text = isProblemFood ? "Remove from Problem Foods" : "Mark as Problem Food";
        ProblemFoodButton.SetDynamicResource(Button.TextColorProperty, isProblemFood ? "HealthAlert" : "Accent");
    }

    private async void EditCustomClicked(object? sender, EventArgs e)
    {
        if (saving || custom is null)
            return;
        saving = true;
        try
        {
            await Navigation.PushAsync(new EntryPage(diary, day, custom: custom, customEditor: true));
        }
        finally
        {
            saving = false;
        }
    }

    private async void RecipeEditorClicked(object? sender, EventArgs e)
    {
        if (saving || recipe is null || recipeCatalog is null)
            return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Recipes)) return;
        saving = true;
        try
        {
            await Navigation.PushAsync(new RecipeEditorPage(diary, recipeCatalog, recipe, detailsPage: this,
                scaling: ReferenceEquals(sender, ScaleRecipeButton)));
        }
        finally { saving = false; }
    }

    private async void CookRecipeClicked(object? sender, EventArgs e)
    {
        if (saving || recipe is null)
            return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Recipes)) return;
        saving = true;
        try
        {
            Portion.Unfocus();
            if (!TryReadPortion(out double amount))
            {
                await DisplayAlertAsync("Check portion", "Enter a positive portion to cook.", "OK");
                return;
            }
            await Navigation.PushAsync(new CookRecipePage(diary, recipe.Id, amount, portionUnit));
        }
        finally { saving = false; }
    }

    private async void PlanRecipeClicked(object? sender, EventArgs e)
    {
        if (saving || recipe is null)
            return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;

        var servings = TryReadPortion(out double amount)
            ? new ServingMeasurements(recipe.GramsPerServing, null).Convert(amount, portionUnit, PortionUnit.Servings)
            : null;
        string selectedMeal = MealPicker.SelectedItem as string ?? "Lunch";
        saving = true;
        try
        {
            await Navigation.PushAsync(new RecipeMealPlanPage(diary, recipe, day, selectedMeal, servings ?? Math.Min(1, recipe.Servings),
                onSaved: Planning ? RefreshDraftProjection : null));
        }
        finally { saving = false; }

        void RefreshDraftProjection()
        {
            LoadDiaryContext(selectedMeal);
            UpdateMeasuredPortion();
        }
    }

    private async void RecipeSourceClicked(object? sender, EventArgs e)
    {
        if (recipe?.Reference is not { } source) return;
        var uri = new Uri(source.Link);
        var visit = new Button { Text = $"Open {uri.IdnHost}", LineBreakMode = LineBreakMode.WordWrap };
        var content = new VerticalStackLayout { Padding = 18, Spacing = 14 };
        content.Add(new Label { Text = recipe.Name, FontAttributes = FontAttributes.Bold, FontSize = 20 });
        content.Add(visit);
        content.Add(new Label { Text = source.Directions ?? "See the original page for directions." });
        var page = new ContentPage { Title = "Source & directions", Content = new ScrollView { Content = content } };
        visit.Clicked += async (_, _) =>
        {
            try
            {
                if (await Browser.Default.OpenAsync(uri, BrowserLaunchMode.External)) return;
            }
            catch (Exception error) when (error is InvalidOperationException or FeatureNotSupportedException) { }
            await page.DisplayAlertAsync("Couldn’t open website", "Check your browser and connection.", "OK");
        };
        await Navigation.PushAsync(page);
    }

    private async void SourceClicked(object? sender, EventArgs e)
    {
        if (providerUri is not null)
            await Browser.Default.OpenAsync(providerUri, BrowserLaunchMode.External);
    }

    private async void BrandedLibraryClicked(object? sender, EventArgs e)
    {
        if (saving || product is not { Source: ProductSource.UsdaBranded } branded)
            return;
        saving = true;
        BrandedLibraryButton.IsEnabled = false;
        try
        {
            if (brandedSaved)
            {
                if (!await DisplayAlertAsync("Remove from Foods?", branded.Name, "Remove", "Cancel"))
                    return;
                await Task.Run(() => diary.DeleteProduct(branded.Key, branded.Source));
                SemanticScreenReader.Default.Announce("Removed from Foods.");
            }
            else
            {
                await Task.Run(() => diary.SaveProduct(branded, editing: false));
                SemanticScreenReader.Default.Announce("Saved to Foods.");
            }
            LoadFavorite();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or ArgumentException)
        {
            ShowError("The saved product could not be updated. Try again.");
        }
        finally
        {
            BrandedLibraryButton.IsEnabled = true;
            saving = false;
        }
    }

    private async void ReviewBarcodeClicked(object? sender, EventArgs e)
    {
        if (saving || product?.Barcode is not string code || !ReviewBarcodeButton.IsEnabled) return;
        ReviewBarcodeButton.IsEnabled = false;
        try
        {
            var (catalog, labels, saved) = await Task.Run(async () =>
            {
                var catalog = await DeviceBranded.OpenAsync();
                return (catalog, catalog.Barcode(code).Where(v => v.Product.Favorite != product.Favorite).ToArray(),
                    diary.ReadBarcodeProducts(code));
            });
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (labels.Length == 0)
            {
                await DisplayAlertAsync("Offline labels", "No other USDA labels for this barcode in the October 2026 catalog.", "OK");
                return;
            }
            var meal = MealPicker.SelectedItem as string;
            await Navigation.PushAsync(new LabelBrowserPage(catalog, labels, saved, alternative =>
                Navigation.PushAsync(new FoodComparisonPage(diary, day, meal, destination, new(product), new(alternative))),
                "Compare", product));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or SqliteException)
        {
            await DisplayAlertAsync("Offline labels", "The saved or offline labels could not be read.", "OK");
        }
        finally { ReviewBarcodeButton.IsEnabled = true; }
    }

    private void UpdateMeasuredPortion()
    {
        bool valid = TryReadPortion(out var amount);
        Nutrition? nutrition = valid ? NutritionForPortion(amount) : null;
        SaveButton.IsEnabled = valid;
        if (PortionShortcuts.IsVisible)
            foreach (var shortcut in PortionShortcuts.Children.OfType<Button>())
                FilterButtons.Select(shortcut, valid && shortcut.CommandParameter is string text &&
                    int.TryParse(text, out int grams) && amount == grams);
        string? serving = !UsesServings ? $"{NutritionFact.FormatNumber(amount)} g"
            : recipe is not null || source?.Nutrition.Details.RecipeId is not null ? Recipe.DescribeServings(amount)
            : DiaryEntry.DescribeServing(custom?.Serving ?? product?.Serving ?? source?.Serving, amount);
        Facts.ShowPortion(valid ? serving : null, nutrition,
            sourceWhenEmpty: source?.Nutrition.Details.CatalogSource ?? food?.Source);
        UpdateHealthChecks(nutrition, valid);
        SetMealCarbPortion(nutrition?.Carbs, valid);
        UpdateCaloriePreview(nutrition?.Calories);
        FormError.Text = PortionError;
        FormError.IsVisible = !valid;
    }

    private void ConfigurePortionInput()
    {
        CatalogPortionButton.IsVisible = food is { Portions.Count: > 0 } && !UsesServings;
        PortionShortcuts.IsVisible = recipe is null && !IsLibraryPortion && !UsesServings && !CatalogPortionButton.IsVisible;
        PortionLabel.Text = UsesServings ? "Servings" : "Portion (g)";
        SemanticProperties.SetDescription(Portion, !UsesServings ? "Portion in grams"
            : product is not null ? "Number of label servings" : "Number of servings");
    }

    private void ConfigurePortionOptions()
    {
        PortionOptions.Configure(GramsPerServing.HasValue, IsLibraryPortion && servingMeasurements.PackageCount.HasValue,
            recipe is null ? "LibraryLog" : "RecipeLog", "LogWholePackage");
        PortionOptions.UnitSelected += PortionUnitSelected;
        PortionOptions.WholePackageSelected += WholePackageClicked;
        PortionOptions.ShowUnit(portionUnit);
        if (IsLibraryPortion && GramsPerServing is double grams)
        {
            ServingBasis.Text = $"1 serving = {grams:G} g";
            ServingBasis.IsVisible = true;
        }
    }

    private void PortionUnitSelected(PortionUnit selected)
    {
        if (GramsPerServing is not double grams || selected == portionUnit)
            return;
        bool valid = TryReadPortion(out double amount);
        var converted = valid ? new ServingMeasurements(grams, null).Convert(amount, portionUnit, selected) : null;
        SelectPortion(selected, converted);
    }

    private void WholePackageClicked(object? sender, EventArgs e)
    {
        if (servingMeasurements.PackageCount is double count)
            SelectPortion(PortionUnit.Servings, count);
    }

    private void SelectPortion(PortionUnit unit, double? amount)
    {
        portionUnit = unit;
        PortionOptions.ShowUnit(unit);
        ConfigurePortionInput();
        generatedPortionAmount = amount;
        SetAmount(Portion, amount);
        UpdateMeasuredPortion();
    }

    private void LoadDiaryContext(string selectedMeal)
    {
        IReadOnlyList<DiaryEntry>? entries = null;
        try
        {
            entries = diary.ReadEntryContext(day, destination, original?.Id);
            if (pendingScans != null) entries = [.. entries, .. pendingScans];
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            // The portion remains editable when diary totals are unavailable.
        }

        MealPicker.ItemsSource = DiaryEntry.MealChoices(entries, selectedMeal, source?.Meal ?? selectedMeal);
        MealPicker.SelectedItem = selectedMeal;

        if (entries is not null)
            loggedCalories = LoggedNutrient.ForDay(entries, nutrition => nutrition.Calories);

        PreviewDate.Text = day.ToString("D", CultureInfo.CurrentCulture);
        bool partial = loggedCalories is { IsComplete: false };
        ProjectionCaption.Text = Planning ? (partial ? "Known projected calories" : "Projected calories")
            : (partial ? "Known calories" : "Diary") + (original is null ? " after adding" : " after saving");
        string entryKind = Planning ? "draft or logged" : "logged";
        ProjectionNote.Text = loggedCalories switch
        {
            null => Planning ? "The projected total could not be loaded." : "The diary total could not be loaded.",
            { IsComplete: false } total => $"{total.KnownEntries:N0} of {total.EntryCount:N0} {entryKind} entries have calorie values.",
            _ => null
        };
        ProjectionNote.IsVisible = ProjectionNote.Text is not null;
        LoadHealthChecks(entries);
        dailyImpact = null;
        DailyImpacts.IsVisible = false;
        if (entries == null) return;
        try
        {
            var goals = diary.ReadDailyGoals();
            if (goals.Length == 0) return;
            dailyImpact = new GoalImpactPanel(DailyImpacts, GoalBaseline.For(goals, entries), Planning);
            if (recipe != null)
                dailyImpact.AddRecipeSizer(recipe.ForPortion(recipeBatch, 1, PortionUnit.Servings),
                    count => SelectPortion(PortionUnit.Servings, count), GoalBaseline.For(GoalBaseline.AdvisorLimits(advisor), entries));
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            ProjectionNote.Text = "Daily nutrient targets unavailable.";
            ProjectionNote.IsVisible = true;
        }
    }

    private void UpdateManualCaloriePreview()
    {
        bool valid = Nutrition.TryParseOptionalAmount(CaloriesInput.Text, source?.Nutrition.Calories, out var calories);
        UpdateCaloriePreview(valid ? calories : null);
    }

    private void UpdateCaloriePreview(double? calories)
    {
        var projection = new NutrientCheck(loggedCalories.GetValueOrDefault(), calories, null);
        PortionCalories.Text = Nutrition.FormatCalories(projection.KnownPortion);
        ProjectedCalories.Text = Nutrition.FormatCalories(loggedCalories.HasValue ? projection.Projected : null);
    }

    private void LoadHealthChecks(IReadOnlyList<DiaryEntry>? entries)
    {
        try
        {
            advisor = diary.ReadHealthAdvisorSettings();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            return;
        }

        if (entries is not null)
        {
            var logged = LoggedNutrient.ForDay(entries, AdvisorNutrient.SaturatedFat);
            loggedSaturatedFat = logged.IsComplete ? logged.Subtotal : null;
        }
        if (recipe is not null || custom is not null || product is not null || food is not null || source is not null)
        {
            if (advisor.Sodium.Enabled)
                AddDailyCheck(AdvisorNutrient.Sodium, advisor.Sodium.Target, entries);
            if (advisor.SaturatedFat.Enabled)
                AddDailyCheck(AdvisorNutrient.SaturatedFat, advisor.SaturatedFat.Target, entries);
        }
        foreach (var (nutrient, maximum) in advisor.Kidney.Nutrients)
            AddDailyCheck(nutrient, maximum, entries, HealthAdvisor.KidneySource);
        if (advisor.MealCarbs.Enabled)
        {
            entriesForCarbCheck = entries;
            mealCarbCheck = new NutrientCheckView(AdvisorNutrient.MealCarbs, null, advisor.MealCarbs.Target, day, includesDraft: Planning);
            HealthCheckRows.Add(mealCarbCheck);
        }

        HealthChecks.IsVisible = dailyChecks.Count > 0 || mealCarbCheck is not null;
    }

    private void AddDailyCheck(AdvisorNutrient nutrient, double? target, IReadOnlyList<DiaryEntry>? entries,
        HealthReference? reference = null)
    {
        LoggedNutrient? logged = entries is null ? null : LoggedNutrient.ForDay(entries, nutrient);
        var view = new NutrientCheckView(nutrient, logged, target, day, includesDraft: Planning, reference: reference);
        dailyChecks.Add(view);
        HealthCheckRows.Add(view);
    }

    private void UpdateHealthChecks(Nutrition? portion, bool validPortion = true)
    {
        dailyImpact?.Update(validPortion ? portion : null);
        foreach (var check in dailyChecks)
            check.Show(portion, validPortion);
        if (!advisor.Labels.Enabled && advisor.Care.Conditions == CareCondition.None && !advisor.Care.Safety.Enabled)
            return;
        var nutrition = portion ?? UnmeasuredNutrition();
        string? name = measured ? recipe?.Name ?? custom?.Name ?? product?.Name ?? food?.Name ?? source?.Name : NameInput.Text?.Trim();
        bool catalogFood = food is not null || (source?.FoodId is not null && source.Name == name);
        var review = PackageLabelReview.Create(advisor, name ?? "", nutrition, catalogFood, loggedSaturatedFat, product?.Source);
        if (displayedReview is { } previous && previous.Ingredients == review.Ingredients && previous.Source == review.Source
            && previous.Checks.SequenceEqual(review.Checks))
            return;
        displayedReview = review;
        FoodReviews.Clear();
        foreach (var check in review.Checks)
            FoodReviews.Add(new PackageLabelCheckView(review, check));
        HealthChecks.IsVisible = review.Checks.Count > 0 || dailyChecks.Count > 0 || mealCarbCheck is not null;
    }

    private Nutrition UnmeasuredNutrition()
    {
        var details = custom?.PerServing.Details ?? product?.Nutrition.Details ?? food?.Per100Grams.Details
            ?? source?.Nutrition.Details ?? default;
        return default(Nutrition) with
        {
            Details = default(NutritionDetails) with
            {
                Ingredients = details.Ingredients,
                ProductSource = details.ProductSource,
                CatalogCategory = details.CatalogCategory,
                CatalogDrink = details.CatalogDrink
            }
        };
    }

    private void UpdateManualNutrientChecks()
    {
        var nutrition = source?.Nutrition ?? default;
        UpdateHealthChecks(nutrition with
        {
            Calories = Read(CaloriesInput, nutrition.Calories),
            Protein = Read(ProteinInput, nutrition.Protein),
            Carbs = Read(CarbsInput, nutrition.Carbs),
            Fat = Read(FatInput, nutrition.Fat),
            Details = ExtraNutrition.IsVisible ? ExtraNutrition.ReadDetails(out _) : nutrition.Details
        });

        static double? Read(Entry input, double? original) =>
            Nutrition.TryParseOptionalAmount(input.Text, original, out var value) ? value : null;
    }

    private void UpdateManualMealCarbPortion()
    {
        bool valid = Nutrition.TryParseOptionalAmount(CarbsInput.Text, source?.Nutrition.Carbs, out var carbs);
        SetMealCarbPortion(valid ? carbs : null, valid);
    }

    private void SetMealCarbPortion(double? carbs, bool valid)
    {
        carbPortion = (carbs, valid);
        UpdateMealCarbCheck();
    }

    private void UpdateMealCarbCheck()
    {
        if (mealCarbCheck is null || MealPicker.SelectedItem is not string meal)
            return;
        LoggedNutrient? logged = entriesForCarbCheck is not null
            ? LoggedNutrient.ForMealCarbs(entriesForCarbCheck, meal) : null;
        mealCarbCheck.ShowForMeal(meal, logged, carbPortion.Amount, carbPortion.IsValid);
    }

    private void ShortcutClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string grams })
        {
            generatedPortionAmount = null;
            Portion.Text = grams;
            Portion.Unfocus();
        }
    }

    private async void CatalogPortionClicked(object? sender, EventArgs e)
    {
        if (food is not { Portions.Count: > 0 } catalogFood || !CatalogPortionButton.IsEnabled)
            return;

        Portion.Unfocus();
        CatalogPortionButton.IsEnabled = false;
        try
        {
            var labels = catalogFood.Portions.Select(portion => portion.Label).ToArray();
            string? choice = await DisplayActionSheetAsync("Serving size", "Cancel", null, labels);
            int index = Array.IndexOf(labels, choice);
            if (index >= 0)
                SelectPortion(PortionUnit.Grams, catalogFood.Portions[index].Grams);
        }
        finally { CatalogPortionButton.IsEnabled = true; }
    }

    private bool TryReadPortion(out double amount)
    {
        bool valid = Nutrition.TryParseOptionalAmount(Portion.Text, generatedPortionAmount, out var parsed);
        amount = parsed.GetValueOrDefault();
        return valid && amount > 0 && (!IsLibraryPortion || ServingScale(amount).HasValue);
    }

    private double? ServingScale(double amount)
    {
        if (!recordedLibraryPortion)
            return servingMeasurements.Convert(amount, portionUnit, PortionUnit.Servings);

        var entry = source!;
        var weight = ServingMeasurements.PositiveAmount(entry.Grams);
        var baseUnit = weight.HasValue ? PortionUnit.Grams : PortionUnit.Servings;
        double? originalAmount = weight ?? entry.Quantity;
        return ServingMeasurements.PositiveAmount(servingMeasurements.Convert(amount, portionUnit, baseUnit) / originalAmount);
    }

    private Nutrition NutritionForPortion(double amount)
    {
        if (recipe is not null)
            return recipe.ForPortion(recipeBatch, amount, portionUnit);
        if (IsLibraryPortion)
            return (custom?.PerServing ?? product?.Nutrition ?? source!.Nutrition).Scale(ServingScale(amount)!.Value);
        if (savedServing)
            return source!.Nutrition.Scale(amount / source.Quantity!.Value);
        if (source is { Grams: double savedGrams } && amount == savedGrams)
            return source.Nutrition;

        if (source is { Grams: > 0, Nutrition.Details.Corrections: not 0 })
            return source.Nutrition.Scale(amount / source.Grams.Value);
        return food is not null
            ? food.Per100Grams.ForGrams(amount)
            : source!.Nutrition.Scale(amount / source.Grams!.Value);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || LabelScan.IsReading || (!customEditor && MealPicker.SelectedItem is not string))
            return;

        string meal = MealPicker.SelectedItem as string ?? DiaryEntry.Meals[0];
        var id = original?.Id ?? 0;
        DiaryEntry entry;
        CustomFood? libraryItem = null;
        if (measured)
        {
            if (!TryReadPortion(out var amount))
            {
                ShowError(PortionError, Portion);
                return;
            }
            if (scanPortion != null && product != null)
            {
                saving = true;
                try
                {
                    scanPortion(new(product, amount, portionUnit));
                    await Navigation.PopAsync();
                }
                catch (Exception ex) when (ex is SqliteException or InvalidDataException)
                {
                    ShowError("Couldn’t update this meal. Reopen Meal Builder and try again.");
                }
                finally { saving = false; }
                return;
            }
            if (recipe is not null)
                entry = recipe.ForDiary(day, meal, recipeBatch, amount, portionUnit);
            else if (custom is not null)
                entry = custom.ForDiary(day, meal, amount, portionUnit);
            else if (product is not null)
                entry = product.ForDiary(day, meal, amount, portionUnit);
            else if (recordedLibraryPortion)
                entry = source! with { Id = id, Day = day, Meal = meal, Grams = UsesServings ? null : amount,
                    Quantity = UsesServings ? amount : null, Nutrition = NutritionForPortion(amount) };
            else if (savedServing)
                entry = source! with { Id = id, Day = day, Meal = meal, Quantity = amount, Nutrition = NutritionForPortion(amount) };
            else
                entry = new(id, day, meal, food?.Name ?? source!.Name, amount, food?.Id ?? source?.FoodId, NutritionForPortion(amount));
        }
        else
        {
            var name = NameInput.Text?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowError("Enter a food name.", NameInput);
                return;
            }
            if (!Nutrition.TryParseOptionalAmount(CaloriesInput.Text, source?.Nutrition.Calories, out var calories) || (RequiresCalories && calories is null))
            {
                ShowError("Enter a calorie amount of zero or more.", CaloriesInput);
                return;
            }
            bool ReadMacro(Entry input, string label, double? previous, out double? value)
            {
                if (Nutrition.TryParseOptionalAmount(input.Text, previous, out value)) return true;
                ShowError($"Enter zero or more grams of {label}, or leave it blank.", input);
                return false;
            }
            if (!ReadMacro(ProteinInput, "protein", source?.Nutrition.Protein, out var protein)
                || !ReadMacro(CarbsInput, "carbs", source?.Nutrition.Carbs, out var carbs)
                || !ReadMacro(FatInput, "fat", source?.Nutrition.Fat, out var fat)) return;
            var details = source?.Nutrition.Details ?? default;
            if (ExtraNutrition.IsVisible)
            {
                details = ExtraNutrition.ReadDetails(out var error);
                if (error is not null)
                {
                    ExtraNutrition.Expand();
                    ShowError(error, ExtraNutrition.InvalidField);
                    return;
                }
            }
            var nutrition = new Nutrition(calories, protein, carbs, fat) { Details = details };
            string? serving = ServingInput.Text?.Trim() is { Length: > 0 } description ? description : null;
            bool keepPortion = serving == source?.PortionDescription;
            if (source is { } recorded && details.ProductSource is { Source: ProductSource.OpenFoodFacts } origin
                && (!string.Equals(name, recorded.Name, StringComparison.Ordinal) || nutrition != recorded.Nutrition || !keepPortion))
            {
                nutrition = nutrition with { Details = details with { ProductSource = origin with { Edited = true } } };
            }
            entry = new(id, day, meal, name, keepPortion ? source?.Grams : null, source?.FoodId, nutrition)
            {
                Serving = keepPortion ? source?.Serving : serving,
                Quantity = keepPortion ? source?.Quantity : serving is null ? null : 1
            };
            if (customEditor || (SaveToLibraryRow.IsVisible && SaveToLibrary.IsToggled))
            {
                if (!ServingMeasurementsFields.TryRead(out var measurements, out var servingError))
                {
                    ShowError(servingError!, ServingMeasurementsFields.InvalidField);
                    return;
                }
                libraryItem = new(custom?.Id ?? Guid.NewGuid().ToString("N"), name, serving ?? "1 serving",
                    nutrition with { Details = details with { CustomFoodId = null, ProductSource = null, CatalogSource = null,
                        ServingMeasurements = measurements } });
                entry = libraryItem.ForDiary(day, meal, 1);
            }
        }

        saving = true;
        try
        {
            if (scanPortion != null && libraryItem != null)
            {
                scanPortion(new ScanPortion(new RecipeIngredient(libraryItem.Name, 1, libraryItem.Serving, null, libraryItem.PerServing)));
                await Navigation.PopAsync();
                return;
            }
            if (!Planning && !customEditor && entry.Id == 0)
            {
                var fixes = await Task.Run(() => diary.SavedOffers(entry));
                if (fixes.Length > 0 && await DisplayAlertAsync("Use saved corrections?",
                    string.Join("\n\n", fixes.Select(f => f.Description)), "Use corrections", "Keep original"))
                    entry = DiaryStore.WithCorrections(entry, fixes);
            }
            if (libraryItem is not null)
                diary.SaveCustomFood(libraryItem, editing: customEditor && custom is not null,
                    entry: customEditor ? null : entry, destination: destination);
            else if (fromScanner && product != null)
                diary.SaveBarcode(entry, destination);
            else
                diary.Save(entry, destination);
            if (customEditor)
            {
                await ReturnToFoodLibraryAsync();
                return;
            }
            await ReturnToDestinationAsync(Navigation, destination);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError(scanPortion != null ? "Couldn’t update the meal. Reopen it and try again."
                : customEditor ? "The custom food could not be saved. Try again."
                : Planning ? "The draft food could not be saved. Try again." : "The entry could not be saved. Try again.");
        }
        finally
        {
            saving = false;
        }
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (saving || LabelScan.IsReading || (original is null && !(customEditor && custom is not null)))
            return;

        saving = true;
        try
        {
            if (customEditor && custom is not null)
            {
                if (await DisplayAlertAsync("Delete custom food?", custom.Name, "Delete", "Cancel"))
                {
                    diary.DeleteCustomFood(custom);
                    await ReturnToFoodLibraryAsync();
                }
                return;
            }
            if (await DisplayAlertAsync(Planning ? "Remove this draft food?" : "Delete this entry?", original!.Name,
                Planning ? "Remove" : "Delete", "Cancel"))
            {
                diary.Delete(original!, destination);
                await ReturnToDestinationAsync(Navigation, destination);
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError(customEditor ? "The custom food could not be deleted. Try again."
                : Planning ? "The draft food could not be removed. Try again." : "The entry could not be deleted. Try again.");
        }
        finally
        {
            saving = false;
        }
    }

    private Task ReturnToFoodLibraryAsync()
    {
        var stack = Navigation.NavigationStack;
        if (stack.Count >= 3 && stack[^2] is EntryPage)
            Navigation.RemovePage(stack[^2]);
        return Navigation.PopAsync();
    }

    private void ShowError(string message, Entry? field = null)
    {
        FormError.Text = message;
        FormError.IsVisible = true;
        if (field != null) Dispatcher.Dispatch(() => field.Focus());
        SemanticScreenReader.Default.Announce(message);
    }

    private static void SetAmount(Entry input, double? amount)
    {
        string? text = amount?.ToString(CultureInfo.CurrentCulture);
        input.MaxLength = Math.Max(input.MaxLength, text?.Length ?? 0);
        input.Text = text;
    }

    internal static Task ReturnToDestinationAsync(INavigation navigation, EntryDestination destination)
    {
        if (destination == EntryDestination.Diary)
            return navigation.PopToRootAsync();

        var stack = navigation.NavigationStack.ToArray();
        int planner = Array.FindLastIndex(stack, page => page is MealPlanPage);
        if (planner < 0 || planner == stack.Length - 1)
            return Task.CompletedTask;
        for (int index = stack.Length - 2; index > planner; index--)
            navigation.RemovePage(stack[index]);
        return navigation.PopAsync();
    }
}
