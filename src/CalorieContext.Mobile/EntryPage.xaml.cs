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
    private PortionUnit portionUnit;
    private double? generatedPortionAmount;
    private readonly double? startingAmount;
    private readonly bool previousLabelPortion;
    private readonly PortionUnit startingUnit;
    private bool settingPortion;
    private readonly bool customEditor;
    private readonly FoodFavorite? favorite;
    private readonly ProblemFood? problemFood;
    private readonly DiaryEntry? original;
    private readonly DiaryEntry? source;
    private readonly EntryDestination destination;
    private readonly bool measured;
    private readonly Uri? providerUri;
    private bool Planning => destination == EntryDestination.Draft;
    private PremiumFeature WriteAccess => Planning ? PremiumFeature.Meals :
        fromScanner || scanPortion != null ? PremiumFeature.Barcode : PremiumFeature.Diary;
    private bool IsLibraryPortion => product is not null || custom is not null || servingMeasurements.HasValues;
    private bool UsesServings => portionUnit == PortionUnit.Servings;
    private double? GramsPerServing => recipe?.GramsPerServing ?? servingMeasurements.Weight;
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
    private bool previewReady;
    private bool updatingMeals;
    private bool finished;
    private int previewVersion;
    private readonly int entryGeneration;
    private bool isFavorite;
    private bool brandedSaved;
    private bool isProblemFood;

    internal EntryPage(DiaryStore diary, DateOnly day, CatalogFood? food = null, DiaryEntry? original = null,
        DiaryEntry? recent = null, string? meal = null, SavedProduct? product = null, EntryDestination destination = EntryDestination.Diary,
        CustomFood? custom = null, bool customEditor = false, Recipe? recipe = null, FoodCatalog? recipeCatalog = null,
        double? initialCatalogGrams = null, double initialRecipeServings = 1, double initialLabelServings = 1,
        Action<ScanPortion>? scanPortion = null, ScanMeal? scans = null, ScanPortion? editingScan = null,
        bool fromScanner = false, ScanDefaults? previousScan = null, RecipeIngredient? preferredPortion = null,
        bool manualDetails = false)
    {
        this.diary = diary;
        entryGeneration = diary.EntryGeneration;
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
        // Resolve the unit from what was logged. A package can have a serving
        // count without a gram conversion, even after its label has been deleted.
        var recorded = source is null || customEditor ? null : ScanPortion.Ingredient(source);
        servingMeasurements = custom?.PerServing.Details.ServingMeasurements
            ?? product?.Nutrition.Details.ServingMeasurements ?? recorded?.Measurements ?? default;
        portionUnit = recorded?.Unit ?? (food is null ? PortionUnit.Servings : PortionUnit.Grams);
        if (editingScan != null) portionUnit = editingScan.Unit;
        else if (previousScan != null) portionUnit = previousScan.Unit;
        else if (preferredPortion != null) portionUnit = preferredPortion.Unit;
        measured = !customEditor && !manualDetails &&
            (recipe is not null || product is not null || custom is not null || food is not null || recorded is not null);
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
        // Do not attach the manual form and recipe controls to Android's
        // native view tree for every catalog lookup.
        if (measured) DetailsStack.Children.Remove(ManualFields);
        if (recipe == null) FoodHeading.Children.Remove(RecipeSummary);
        EntryLayout.SizeChanged += (_, _) => FitActionTray();
        SystemBarGap.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RowDefinition.Height)) FitActionTray();
        };
        Portion.Focused += (_, _) => FitActionTray();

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
            previewReady = true;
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
            MealPicker.ItemsSource = DiaryEntry.MealChoices(null, selectedMeal, source?.Meal ?? selectedMeal);
            MealPicker.SelectedItem = selectedMeal;
            PreviewDate.Text = day.ToString("D", CultureInfo.CurrentCulture);
            ProjectionCaption.Text = "Reading diary…";
            SaveButton.IsEnabled = false;
            BrandedLibraryButton.IsEnabled = false;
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
            FoodName.Text = recorded?.Name ?? recipe?.Name ?? custom?.Name ?? product?.Name ?? food!.Name;
            if (original != null)
            {
                PortionHint.IsVisible = true;
                PortionHint.Text = Planning ? "Changing the amount updates only this draft food."
                    : "Changing the amount updates only this diary entry.";
                ManualDetailsButton.IsVisible = original.SourceName is null && !original.HasLeftover;
            }
            Portion.AutomationId = recipe is not null ? "RecipePortionAmount" : product is not null ? "ProductServings"
                : UsesServings ? "PortionServings" : "PortionGrams";
            ConfigurePortionOptions();
            ConfigurePortionInput();
            generatedPortionAmount = editingScan != null ? editingScan.Amount
                : preferredPortion != null ? preferredPortion.Amount
                : previousScan != null ? previousScan.Amount
                : recipe is not null ? initialRecipeServings
                : custom != null || product != null ? initialLabelServings
                : recorded?.Amount ?? initialCatalogGrams ?? 100;
            startingAmount = generatedPortionAmount;
            startingUnit = portionUnit;
            if (previousScan != null && original == null)
            {
                PortionHint.Text = $"Last scanned portion · {previousScan.Description}. Change the amount below for this entry.";
                PortionHint.IsVisible = true;
            }
            previousLabelPortion = previousScan != null &&
                (startingUnit != PortionUnit.Servings || startingAmount != 1);
            if (scanPortion != null)
            {
                Title = "Scanned portion";
                SaveButton.Text = editingScan == null ? "Add to meal" : "Update portion";
                MealPicker.IsEnabled = false;
                ProjectionCaption.Text = "With this meal";
            }
            SetAmount(Portion, generatedPortionAmount);
            Portion.TextChanged += (_, _) => { if (!settingPortion) UpdateMeasuredPortion(); };
            UpdateMeasuredPortion();
        }
        else
        {
            ManualFields.IsVisible = true;
            if (manualDetails)
            {
                Title = "Edit manual details";
                ServingLabel.Text = "Description of this portion (optional)";
            }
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
            if (!customEditor)
            {
                foreach (var input in new[] { NameInput, ProteinInput, CaloriesInput, CarbsInput, FatInput })
                    input.TextChanged += (_, _) => UpdateManualNutrientChecks();
                ExtraNutrition.AmountsChanged += (_, _) => UpdateManualNutrientChecks();
                CarbsInput.TextChanged += (_, _) => UpdateManualMealCarbPortion();
            }
        }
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
            MealPicker.SelectedIndexChanged += (_, _) => { if (!updatingMeals) entryChanged = true; };
        }
    }

    private bool entryChanged;

    private void FitActionTray()
    {
        // Keep the date and facts scrollable even with large text, landscape
        // or the IME covering the bottom of a small display.
        var available = EntryLayout.Height - SystemBarGap.Height.Value;
        if (available <= 0) return;
        var max = Math.Max(72, Math.Floor(available * .68) - ActionTray.Padding.VerticalThickness);
        if (ActionScroll.MaximumHeightRequest == max) return;
        ActionScroll.MaximumHeightRequest = max;
        if (Portion.IsFocused && ActionScroll.Height > max)
            Dispatcher.Dispatch(() => _ = ActionScroll.ScrollToAsync(Portion, ScrollToPosition.MakeVisible, false));
    }

    private async void ManualDetailsClicked(object? sender, EventArgs e)
    {
        if (saving || original == null) return;
        saving = true;
        try
        {
            if (entryChanged && !await DisplayAlertAsync("Use saved portion?",
                "Editing the manual details will discard unsaved changes to the amount or meal.", "Continue", "Cancel")) return;
            await Navigation.PushAsync(new EntryPage(diary, day, original: original, destination: destination,
                recipeCatalog: recipeCatalog, manualDetails: true));
        }
        finally { saving = false; }
    }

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

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        StartTrackingFooterInsets();
        if (!customEditor && !finished) await RefreshPreviewAsync();
    }

    private async void RetryPreviewClicked(object? sender, EventArgs e) => await RefreshPreviewAsync();

    private async Task RefreshPreviewAsync()
    {
        int version = ++previewVersion;
        previewReady = false;
        RetryPreview.IsVisible = false;
        SaveButton.IsEnabled = BrandedLibraryButton.IsEnabled = false;
        ProblemFoodButton.IsVisible = FavoriteButton.IsVisible = ReviewBarcodeButton.IsVisible = false;
        HealthChecks.IsVisible = DailyImpacts.IsVisible = false;
        ProjectionCaption.Text = "Reading diary…";
        ProjectionNote.IsVisible = false;
        loggedCalories = null;
        ProjectedCalories.Text = "—";
        EntryPreview preview;
        try
        {
            preview = await Task.Run(() => diary.ReadEntryPreview(day, destination, original?.Id, favorite,
                problemFood?.Key, pendingScans));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (version != previewVersion) return;
            ProjectionCaption.Text = "Diary unavailable";
            RetryPreview.IsVisible = true;
            return;
        }
        if (version != previewVersion || finished) return;
        LoadDiaryContext(preview);
        ApplyFavorite(preview.Favorite);
        if (problemFood != null)
        {
            isProblemFood = preview.ProblemFood;
            ShowProblemFood();
            ProblemFoodButton.IsVisible = true;
        }
        previewReady = true;
        // Re-read the current controls. The user may have edited the portion
        // or changed meals while the database read was running.
        if (measured) UpdateMeasuredPortion();
        else
        {
            UpdateManualCaloriePreview();
            UpdateManualNutrientChecks();
            UpdateManualMealCarbPortion();
            SaveButton.IsEnabled = true;
        }
    }

    private void ApplyFavorite(bool? state)
    {
        if (favorite == null) return;
        isFavorite = state == true;
        FavoriteButton.IsVisible = state.HasValue;
        ReviewBarcodeButton.IsVisible = state.HasValue && product?.Barcode is not null && scanPortion == null;
        ShowFavorite();
        if (product?.Source != ProductSource.UsdaBranded) return;
        brandedSaved = state.HasValue;
        BrandedLibraryButton.Text = brandedSaved ? "Remove from Foods" : "Save to Foods";
        BrandedLibraryButton.IsEnabled = true;
    }

    private async void FavoriteClicked(object? sender, EventArgs e)
    {
        if (favorite is not { } selection || !FavoriteButton.IsEnabled || saving)
            return;
        FavoriteButton.IsEnabled = false;
        try
        {
            bool next = !isFavorite;
            await Task.Run(() => diary.SetFoodFavorite(selection, next));
            isFavorite = next;
            ShowFavorite();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Favorites", "This favorite could not be updated.", "OK");
        }
        finally { FavoriteButton.IsEnabled = true; }
    }

    private void ShowFavorite() => FavoriteButton.Text = isFavorite ? "★ Remove from Favorites" : "☆ Add to Favorites";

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
            await Navigation.PushAsync(new RecipeMealPlanPage(diary, recipe, day, selectedMeal, servings ?? Math.Min(1, recipe.Servings)));
        }
        finally { saving = false; }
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
            if (favorite is { } key) ApplyFavorite(await Task.Run(() => diary.ReadFavoriteState(key)));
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
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Barcode)) return;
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
        bool valid = TryReadPortion(out var amount, out var entry);
        Nutrition? nutrition = entry?.Nutrition;
        SaveButton.IsEnabled = valid && previewReady && !finished;
        bool changed = !valid || portionUnit != startingUnit || amount != startingAmount;
        RestorePortion.IsVisible = startingAmount.HasValue && (changed || previousLabelPortion);
        RestorePortion.Text = changed ? "Reset portion" : "Use 1 label serving";
        if (PortionShortcuts.IsVisible)
            foreach (var shortcut in PortionShortcuts.Children.OfType<Button>())
                FilterButtons.Select(shortcut, valid && shortcut.CommandParameter is string text &&
                    int.TryParse(text, out int grams) && amount == grams);
        string? serving = !UsesServings ? $"{NutritionFact.FormatNumber(amount)} g"
            : entry?.PortionDescription ?? Recipe.DescribeServings(amount);
        Facts.ShowPortion(valid ? serving : null, nutrition,
            sourceWhenEmpty: source?.Nutrition.Details.CatalogSource ?? food?.Source);
        PortionMacros.IsVisible = valid && source is not null;
        if (PortionMacros.IsVisible && nutrition is { } values)
            PortionMacros.Text = $"Protein {Nutrition.FormatGrams(values.Protein)} · Carbs {Nutrition.FormatGrams(values.Carbs)} · Fat {Nutrition.FormatGrams(values.Fat)}";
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
        else if (source != null && UsesServings && source.Serving != "1 serving")
        {
            ServingBasis.Text = source.Serving is { Length: > 0 } label
                ? $"1 serving = {label}" : "1 serving is the original logged portion.";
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
        settingPortion = true;
        try { SetAmount(Portion, amount); }
        finally { settingPortion = false; }
        UpdateMeasuredPortion();
    }

    private void RestorePortionClicked(object? sender, EventArgs e)
    {
        Portion.Unfocus();
        if (previousLabelPortion && portionUnit == startingUnit &&
            TryReadPortion(out double amount) && amount == startingAmount)
            SelectPortion(PortionUnit.Servings, 1);
        else SelectPortion(startingUnit, startingAmount);
    }

    private void LoadDiaryContext(EntryPreview preview)
    {
        var entries = preview.Entries;
        var selectedMeal = MealPicker.SelectedItem as string ?? DiaryEntry.Meals[0];
        var choices = DiaryEntry.MealChoices(entries, selectedMeal, source?.Meal ?? selectedMeal);
        if (MealPicker.ItemsSource is not string[] previous || !previous.SequenceEqual(choices))
        {
            updatingMeals = true;
            MealPicker.ItemsSource = choices;
            MealPicker.SelectedItem = selectedMeal;
            updatingMeals = false;
        }
        loggedCalories = LoggedNutrient.ForDay(entries, nutrition => nutrition.Calories);
        bool partial = loggedCalories is { IsComplete: false };
        ProjectionCaption.Text = scanPortion != null ? "With this meal"
            : Planning ? (partial ? "Known projected calories" : "Projected calories")
            : (partial ? "Known calories" : "Diary") + (original is null ? " after adding" : " after saving");
        string entryKind = Planning ? "draft or logged" : "logged";
        ProjectionNote.Text = loggedCalories switch
        {
            null => Planning ? "The projected total could not be loaded." : "The diary total could not be loaded.",
            { IsComplete: false } total => $"{total.KnownEntries:N0} of {total.EntryCount:N0} {entryKind} entries have calorie values.",
            _ => null
        };
        ProjectionNote.IsVisible = ProjectionNote.Text is not null;
        advisor = preview.Advisor;
        LoadHealthChecks(entries);
        dailyImpact = null;
        DailyImpacts.Children.Clear();
        DailyImpacts.IsVisible = false;
        if (preview.Goals.Length == 0) return;
        dailyImpact = new GoalImpactPanel(DailyImpacts, preview.Goals, Planning);
        if (recipe != null)
            dailyImpact.AddRecipeSizer(recipe.ForPortion(recipeBatch, 1, PortionUnit.Servings),
                count => SelectPortion(PortionUnit.Servings, count), preview.RecipeLimits);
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
        foreach (var check in dailyChecks) HealthCheckRows.Children.Remove(check);
        dailyChecks.Clear();
        if (mealCarbCheck != null) HealthCheckRows.Children.Remove(mealCarbCheck);
        mealCarbCheck = null;
        entriesForCarbCheck = null;
        displayedReview = null;
        FoodReviews.Clear();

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
        if (!previewReady) return;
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
        if (!previewReady || dailyImpact == null && dailyChecks.Count == 0 && !advisor.Labels.Enabled &&
            advisor.Care.Conditions == CareCondition.None && !advisor.Care.Safety.Enabled) return;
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

    private bool TryReadPortion(out double amount) => TryReadPortion(out amount, out _);

    // Use exactly the same entry for preview and save. In particular, a catalog
    // match is useful for portion choices but must not replace recorded nutrition.
    private bool TryReadPortion(out double amount, out DiaryEntry? entry)
    {
        entry = null;
        bool valid = Nutrition.TryParseOptionalAmount(Portion.Text, generatedPortionAmount, out var parsed);
        amount = parsed.GetValueOrDefault();
        if (!valid || ServingMeasurements.PositiveAmount(amount) is null) return false;
        var meal = MealPicker.SelectedItem as string ?? DiaryEntry.Meals[0];
        if (source is not null)
        {
            if (source.WithPortion(amount, portionUnit) is not { } resized) return false;
            entry = resized with { Id = original?.Id ?? 0, Day = day, Meal = meal };
            return true;
        }
        if (IsLibraryPortion && servingMeasurements.Convert(amount, portionUnit, PortionUnit.Servings) is null)
            return false;
        var portion = recipe?.ForDiary(day, meal, recipeBatch, amount, portionUnit)
            ?? custom?.ForDiary(day, meal, amount, portionUnit)
            ?? product?.ForDiary(day, meal, amount, portionUnit)
            ?? new DiaryEntry(0, day, meal, food!.Name, amount, food.Id, food.Per100Grams.ForGrams(amount));
        if (!Recipe.HasFiniteAmounts(portion.Nutrition)) return false;
        entry = portion;
        return true;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || finished || !previewReady || LabelScan.IsReading || (!customEditor && MealPicker.SelectedItem is not string))
            return;
        if (!await PremiumAccess.RequireAsync(this, WriteAccess)) return;

        string meal = MealPicker.SelectedItem as string ?? DiaryEntry.Meals[0];
        var id = original?.Id ?? 0;
        DiaryEntry entry;
        CustomFood? libraryItem = null;
        if (measured)
        {
            if (!TryReadPortion(out var amount, out var portion) || portion is null)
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
                    finished = true;
                    await Navigation.PopAsync();
                }
                catch (Exception ex) when (ex is SqliteException or InvalidDataException)
                {
                    ShowError("Couldn’t update this meal. Reopen Meal Builder and try again.");
                }
                finally { saving = false; }
                return;
            }
            entry = portion;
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
        EntryLayout.IsEnabled = false;
        try
        {
            if (scanPortion != null && libraryItem != null)
            {
                scanPortion(new ScanPortion(new RecipeIngredient(libraryItem.Name, 1, libraryItem.Serving, null, libraryItem.PerServing)));
                finished = true;
                await Navigation.PopAsync();
                return;
            }
            if (!Planning && !customEditor && entry.Id == 0)
            {
                var fixes = await Task.Run(() => diary.SavedOffers(entry));
                if (Navigation.NavigationStack.LastOrDefault() != this) return;
                if (fixes.Length > 0 && await DisplayAlertAsync("Use saved corrections?",
                    string.Join("\n\n", fixes.Select(f => f.Description)), "Use corrections", "Keep original"))
                    entry = DiaryStore.WithCorrections(entry, fixes);
            }
            if (Navigation.NavigationStack.LastOrDefault() != this ||
                !await PremiumAccess.RequireAsync(this, WriteAccess)) return;
            bool committed = await Task.Run(() =>
            {
                if (original != null)
                    return diary.TryChangeEntry(original, entry, destination, entryGeneration);
                if (libraryItem is not null)
                    diary.SaveCustomFood(libraryItem, editing: customEditor && custom is not null,
                        entry: customEditor ? null : entry, destination: destination);
                else if (fromScanner && product != null)
                    diary.SaveBarcode(entry, destination);
                else
                    diary.Save(entry, destination);
                return true;
            });
            if (!committed) { await CloseChangedEntryAsync(); return; }
            finished = true;
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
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
            if (!finished) EntryLayout.IsEnabled = true;
        }
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async Task CloseChangedEntryAsync()
    {
        finished = true;
        if (Navigation.NavigationStack.LastOrDefault() != this) return;
        await DisplayAlertAsync("Entry changed", "Nothing was changed. Reopen the food to review its current portion.", "OK");
        if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (saving || finished || LabelScan.IsReading || (original is null && !(customEditor && custom is not null)))
            return;

        saving = true;
        try
        {
            if (customEditor && custom is not null)
            {
                if (await DisplayAlertAsync("Delete custom food?", custom.Name, "Delete", "Cancel"))
                {
                    if (!await PremiumAccess.RequireAsync(this, WriteAccess)) return;
                    await Task.Run(() => diary.DeleteCustomFood(custom));
                    finished = true;
                    if (Navigation.NavigationStack.LastOrDefault() == this) await ReturnToFoodLibraryAsync();
                }
                return;
            }
            if (await DisplayAlertAsync(Planning ? "Remove this draft food?" : "Delete this entry?", original!.Name,
                Planning ? "Remove" : "Delete", "Cancel"))
            {
                if (Navigation.NavigationStack.LastOrDefault() != this) return;
                if (!await PremiumAccess.RequireAsync(this, WriteAccess)) return;
                if (!await Task.Run(() => diary.TryChangeEntry(original!, null, destination, entryGeneration)))
                {
                    await CloseChangedEntryAsync();
                    return;
                }
                finished = true;
                if (Navigation.NavigationStack.LastOrDefault() == this)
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
