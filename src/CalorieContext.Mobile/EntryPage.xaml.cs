using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class EntryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly CatalogFood? food;
    private readonly SavedProduct? product;
    private readonly DiaryEntry? original;
    private readonly DiaryEntry? source;
    private readonly EntryDestination destination;
    private readonly bool measured;
    private readonly bool savedServing;
    private readonly string? providerBarcode;
    private bool Planning => destination == EntryDestination.Draft;
    private bool UsesServings => product is not null || savedServing;
    private double? ServingAmount => product is not null ? 1 : source?.Quantity;
    private string PortionError => UsesServings ? "Enter a number of servings greater than zero." : "Enter a portion greater than zero grams.";
    private LoggedNutrient? loggedCalories;
    private readonly List<NutrientCheckView> dailyChecks = [];
    private NutrientCheckView? mealCarbCheck;
    private IReadOnlyList<DiaryEntry>? entriesForCarbCheck;
    private (double? Amount, bool IsValid) carbPortion;
    private bool RequiresCalories => source is null || source.Nutrition.Calories.HasValue;
    private bool saving;

    internal EntryPage(DiaryStore diary, DateOnly day, CatalogFood? food = null, DiaryEntry? original = null,
        DiaryEntry? recent = null, string? meal = null, SavedProduct? product = null, EntryDestination destination = EntryDestination.Diary)
    {
        this.diary = diary;
        this.day = day;
        this.food = food;
        this.product = product;
        this.original = original;
        this.destination = destination;
        source = original ?? recent;
        bool savedGrams = (Planning ? source : recent)?.Grams is double grams && double.IsFinite(grams) && grams > 0;
        savedServing = Planning && source is { Grams: null, Serving.Length: > 0, Quantity: double quantity }
            && double.IsFinite(quantity) && quantity > 0;
        measured = product is not null || food is not null || savedGrams || savedServing;
        InitializeComponent();

        CatalogSource.Text = product?.SourceName ?? source?.SourceName ?? (food is not null ? DiaryEntry.UsdaSource : null);
        CatalogSource.IsVisible = CatalogSource.Text is not null;
        var provenance = source?.Nutrition.Details.ProductSource;
        providerBarcode = product?.Source == ProductSource.OpenFoodFacts ? product.Barcode
            : provenance?.Source == ProductSource.OpenFoodFacts ? GlobalTradeItemNumber.Normalize(provenance.Barcode) : null;
        ProviderSource.IsVisible = providerBarcode is not null;
        Title = original is not null ? "Edit entry" : measured || recent is not null ? "Food details" : "Log food";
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

        LoadDiaryContext(selectedMeal);

        if (measured)
        {
            CatalogFields.IsVisible = true;
            PortionShortcuts.IsVisible = !UsesServings;
            Facts.IsVisible = true;
            FoodName.Text = product?.Name ?? food?.Name ?? source!.Name;
            Portion.AutomationId = product is not null ? "ProductServings" : savedServing ? "PortionServings" : "PortionGrams";
            if (UsesServings)
            {
                PortionLabel.Text = "Servings";
                SemanticProperties.SetDescription(Portion, product is not null ? "Number of label servings" : "Number of servings");
            }
            SetAmount(Portion, UsesServings ? ServingAmount : source?.Grams ?? 100);
            Portion.TextChanged += (_, _) => UpdateMeasuredPortion();
            UpdateMeasuredPortion();
        }
        else
        {
            ManualFields.IsVisible = true;
            Grid.SetColumn(MealFields, 0);
            Grid.SetColumnSpan(MealFields, 2);
            FoodHeading.IsVisible = source is not null;
            if (source is not null)
            {
                NameInput.MaxLength = Math.Max(NameInput.MaxLength, source.Name.Length);
                FoodName.Text = source.Name;
                Facts.IsVisible = true;
                Facts.ShowPortion(source.PortionDescription, source.Nutrition, previouslyLogged: !Planning || original is null);
            }
            if (!RequiresCalories)
            {
                CaloriesLabel.Text = "Calories for this portion (kcal, optional)";
                SemanticProperties.SetDescription(CaloriesInput, "Calories for this portion in kilocalories, optional");
            }
            NameInput.Text = source?.Name;
            SetAmount(CaloriesInput, source?.Nutrition.Calories);
            SetAmount(ProteinInput, source?.Nutrition.Protein);
            SetAmount(CarbsInput, source?.Nutrition.Carbs);
            SetAmount(FatInput, source?.Nutrition.Fat);
            CaloriesInput.TextChanged += (_, _) => UpdateManualCaloriePreview();
            UpdateManualCaloriePreview();
            if (dailyChecks.Count > 0)
            {
                ProteinInput.TextChanged += (_, _) => UpdateManualNutrientChecks();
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
    }

    private async void SourceClicked(object? sender, EventArgs e)
    {
        if (providerBarcode is string barcode)
            await Browser.Default.OpenAsync(OpenFoodFactsClient.SourceUri(barcode), BrowserLaunchMode.External);
    }

    private void UpdateMeasuredPortion()
    {
        bool valid = TryReadPortion(out var amount);
        Nutrition? nutrition = valid ? NutritionForPortion(amount) : null;
        SaveButton.IsEnabled = valid;
        string? serving = UsesServings ? DiaryEntry.DescribeServing(product?.Serving ?? source?.Serving, amount)
            : $"{NutritionFact.FormatNumber(amount)} g";
        Facts.ShowPortion(valid ? serving : null, nutrition);
        UpdateHealthChecks(nutrition, valid);
        SetMealCarbPortion(nutrition?.Carbs, valid);
        UpdateCaloriePreview(nutrition?.Calories);
        FormError.Text = PortionError;
        FormError.IsVisible = !valid;
    }

    private void LoadDiaryContext(string selectedMeal)
    {
        IReadOnlyList<DiaryEntry>? entries = null;
        try
        {
            entries = diary.ReadEntryContext(day, destination, original?.Id);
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
        HealthAdvisorSettings settings;
        try
        {
            settings = diary.ReadHealthAdvisorSettings();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            return;
        }

        if (settings.Labels.Enabled)
        {
            var details = product?.Nutrition.Details ?? source?.Nutrition.Details ?? default;
            var review = PackageLabelReview.Create(settings.Labels, details, product?.Source);
            foreach (var check in review.Checks)
                HealthCheckRows.Add(new PackageLabelCheckView(review, check));
        }
        if (product is not null || food is not null || source is not null)
        {
            if (settings.Sodium.Enabled)
                AddDailyCheck(AdvisorNutrient.Sodium, settings.Sodium.Target, entries);
            if (settings.SaturatedFat.Enabled)
                AddDailyCheck(AdvisorNutrient.SaturatedFat, settings.SaturatedFat.Target, entries);
        }
        foreach (var (nutrient, maximum) in settings.Kidney.Nutrients)
            AddDailyCheck(nutrient, maximum, entries, HealthAdvisor.KidneySource);
        if (settings.MealCarbs.Enabled)
        {
            entriesForCarbCheck = entries;
            mealCarbCheck = new NutrientCheckView(AdvisorNutrient.MealCarbs, null, settings.MealCarbs.Target, day, includesDraft: Planning);
            HealthCheckRows.Add(mealCarbCheck);
        }

        HealthChecks.IsVisible = HealthCheckRows.Children.Count > 1;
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
        foreach (var check in dailyChecks)
            check.Show(portion, validPortion);
    }

    private void UpdateManualNutrientChecks()
    {
        var nutrition = source?.Nutrition ?? default;
        bool valid = Nutrition.TryParseOptionalAmount(ProteinInput.Text, nutrition.Protein, out var protein);
        UpdateHealthChecks(nutrition with { Protein = valid ? protein : null });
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
            Portion.Text = grams;
            Portion.Unfocus();
        }
    }

    private bool TryReadPortion(out double amount)
    {
        bool valid = Nutrition.TryParseOptionalAmount(Portion.Text, UsesServings ? ServingAmount : source?.Grams, out var parsed);
        amount = parsed.GetValueOrDefault();
        return valid && amount > 0;
    }

    private Nutrition NutritionForPortion(double amount)
    {
        if (product is not null)
            return product.Nutrition.Scale(amount);
        if (savedServing)
            return source!.Nutrition.Scale(amount / source.Quantity!.Value);
        if (source is { Grams: double savedGrams } && amount == savedGrams)
            return source.Nutrition;

        return food is not null
            ? food.Per100Grams.ForGrams(amount)
            : source!.Nutrition.Scale(amount / source.Grams!.Value);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || MealPicker.SelectedItem is not string meal)
            return;

        var id = original?.Id ?? 0;
        DiaryEntry entry;
        if (measured)
        {
            if (!TryReadPortion(out var amount))
            {
                ShowError(PortionError);
                return;
            }
            if (product is not null)
                entry = product.ForDiary(day, meal, amount);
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
                ShowError("Enter a food name.");
                return;
            }
            if (!Nutrition.TryParseOptionalAmount(CaloriesInput.Text, source?.Nutrition.Calories, out var calories) || (RequiresCalories && calories is null))
            {
                ShowError("Enter a calorie amount of zero or more.");
                return;
            }
            if (!Nutrition.TryParseOptionalAmount(ProteinInput.Text, source?.Nutrition.Protein, out var protein)
                || !Nutrition.TryParseOptionalAmount(CarbsInput.Text, source?.Nutrition.Carbs, out var carbs)
                || !Nutrition.TryParseOptionalAmount(FatInput.Text, source?.Nutrition.Fat, out var fat))
            {
                ShowError("Enter zero or more grams for each macro, or leave its field blank.");
                return;
            }
            var details = source?.Nutrition.Details ?? default;
            var nutrition = new Nutrition(calories, protein, carbs, fat) { Details = details };
            if (source is { } recorded && details.ProductSource is { Source: ProductSource.OpenFoodFacts } origin
                && (!string.Equals(name, recorded.Name, StringComparison.Ordinal) || nutrition != recorded.Nutrition))
            {
                nutrition = nutrition with { Details = details with { ProductSource = origin with { Edited = true } } };
            }
            entry = new(id, day, meal, name, source?.Grams, source?.FoodId, nutrition)
            {
                Serving = source?.Serving,
                Quantity = source?.Quantity
            };
        }

        saving = true;
        try
        {
            diary.Save(entry, destination);
            await ReturnToDestinationAsync(Navigation, destination);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError(Planning ? "The draft food could not be saved. Try again." : "The entry could not be saved. Try again.");
        }
        finally
        {
            saving = false;
        }
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (saving || original is null)
            return;

        saving = true;
        try
        {
            if (await DisplayAlertAsync(Planning ? "Remove this draft food?" : "Delete this entry?", original.Name,
                Planning ? "Remove" : "Delete", "Cancel"))
            {
                diary.Delete(original, destination);
                await ReturnToDestinationAsync(Navigation, destination);
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError(Planning ? "The draft food could not be removed. Try again." : "The entry could not be deleted. Try again.");
        }
        finally
        {
            saving = false;
        }
    }

    private void ShowError(string message)
    {
        FormError.Text = message;
        FormError.IsVisible = true;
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
