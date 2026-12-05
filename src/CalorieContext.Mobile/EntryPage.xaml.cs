using System.Globalization;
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
    private readonly bool measured;
    private string PortionError => product is null ? "Enter a portion greater than zero grams." : "Enter a number of servings greater than zero.";
    private LoggedNutrient? loggedCalories;
    private NutrientCheckView? sodiumCheck;
    private NutrientCheckView? saturatedFatCheck;
    private NutrientCheckView? mealCarbCheck;
    private IReadOnlyList<DiaryEntry>? entriesForCarbCheck;
    private (double? Amount, bool IsValid) carbPortion;
    private bool RequiresCalories => source is null || source.Nutrition.Calories.HasValue;
    private bool saving;

    internal EntryPage(DiaryStore diary, DateOnly day, CatalogFood? food = null, DiaryEntry? original = null,
        DiaryEntry? recent = null, string? meal = null, SavedProduct? product = null)
    {
        this.diary = diary;
        this.day = day;
        this.food = food;
        this.product = product;
        this.original = original;
        source = original ?? recent;
        measured = product is not null || food is not null ||
            (recent?.Grams is double previousGrams && double.IsFinite(previousGrams) && previousGrams > 0);
        InitializeComponent();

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

        LoadDiaryContext(selectedMeal);

        if (measured)
        {
            CatalogFields.IsVisible = true;
            PortionShortcuts.IsVisible = product is null;
            CatalogSource.IsVisible = product is not null || food is not null || source?.FoodId.HasValue == true;
            Facts.IsVisible = true;
            FoodName.Text = product?.Name ?? food?.Name ?? source!.Name;
            Portion.AutomationId = product is null ? "PortionGrams" : "ProductServings";
            if (product is not null)
            {
                CatalogSource.Text = "Saved package label";
                PortionLabel.Text = "Servings";
                SemanticProperties.SetDescription(Portion, "Number of label servings");
            }
            SetAmount(Portion, product is null ? source?.Grams ?? 100 : 1);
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
                Facts.ShowPortion(source.PortionDescription, source.Nutrition, previouslyLogged: true);
                UpdateHealthChecks(source.Nutrition);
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
            if (mealCarbCheck is not null)
            {
                CarbsInput.TextChanged += (_, _) => UpdateManualMealCarbPortion();
                UpdateManualMealCarbPortion();
            }
        }
        if (mealCarbCheck is not null)
            MealPicker.SelectedIndexChanged += (_, _) => UpdateMealCarbCheck();
    }

    private void UpdateMeasuredPortion()
    {
        bool valid = TryReadPortion(out var amount);
        Nutrition? nutrition = valid ? NutritionForPortion(amount) : null;
        SaveButton.IsEnabled = valid;
        string? serving = product is null ? $"{NutritionFact.FormatNumber(amount)} g" : DiaryEntry.DescribeServing(product.Serving, amount);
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
            entries = diary.ReadDay(day);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            // The portion remains editable when diary totals are unavailable.
        }

        MealPicker.ItemsSource = DiaryEntry.MealChoices(entries, selectedMeal, source?.Meal ?? selectedMeal);
        MealPicker.SelectedItem = selectedMeal;

        if (entries is not null)
            loggedCalories = LoggedNutrient.ForDay(entries, nutrition => nutrition.Calories, original?.Id);

        PreviewDate.Text = day.ToString("D", CultureInfo.CurrentCulture);
        bool partial = loggedCalories is { IsComplete: false };
        ProjectionCaption.Text = (partial ? "Known calories" : "Diary") + (original is null ? " after adding" : " after saving");
        ProjectionNote.Text = loggedCalories switch
        {
            null => "The diary total could not be loaded.",
            { IsComplete: false } total => $"{total.KnownEntries:N0} of {total.EntryCount:N0} logged entries have calorie values.",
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

        if (product is not null || food is not null || source is not null)
        {
            if (settings.Sodium.Enabled)
                sodiumCheck = AddCheck(AdvisorNutrient.Sodium, settings.Sodium.Target, entries);
            if (settings.SaturatedFat.Enabled)
                saturatedFatCheck = AddCheck(AdvisorNutrient.SaturatedFat, settings.SaturatedFat.Target, entries);
        }
        if (settings.MealCarbs.Enabled)
        {
            entriesForCarbCheck = entries;
            mealCarbCheck = new NutrientCheckView(AdvisorNutrient.MealCarbs, null, settings.MealCarbs.Target, day);
            HealthCheckRows.Add(mealCarbCheck);
        }

        HealthChecks.IsVisible = sodiumCheck is not null || saturatedFatCheck is not null || mealCarbCheck is not null;
    }

    private NutrientCheckView AddCheck(AdvisorNutrient nutrient, double? target, IReadOnlyList<DiaryEntry>? entries)
    {
        LoggedNutrient? logged = entries is null ? null : LoggedNutrient.ForDay(entries, nutrient, original?.Id);
        var view = new NutrientCheckView(nutrient, logged, target, day);
        HealthCheckRows.Add(view);
        return view;
    }

    private void UpdateHealthChecks(Nutrition? portion, bool validPortion = true)
    {
        sodiumCheck?.Show(portion, validPortion);
        saturatedFatCheck?.Show(portion, validPortion);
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
            ? LoggedNutrient.ForMealCarbs(entriesForCarbCheck, meal, original?.Id) : null;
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
        bool valid = Nutrition.TryParseOptionalAmount(Portion.Text, source?.Grams, out var parsed);
        amount = parsed.GetValueOrDefault();
        return valid && amount > 0;
    }

    private Nutrition NutritionForPortion(double amount)
    {
        if (product is not null)
            return product.Nutrition.Scale(amount);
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
            entry = product is not null ? product.ForDiary(day, meal, amount)
                : new(id, day, meal, food?.Name ?? source!.Name, amount, food?.Id ?? source?.FoodId, NutritionForPortion(amount));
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
            var nutrition = new Nutrition(calories, protein, carbs, fat)
            {
                Details = source?.Nutrition.Details ?? default
            };
            entry = new(id, day, meal, name, source?.Grams, source?.FoodId, nutrition)
            {
                Serving = source?.Serving,
                Quantity = source?.Quantity
            };
        }

        saving = true;
        try
        {
            diary.Save(entry);
            await Navigation.PopToRootAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("The entry could not be saved. Try again.");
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
            if (await DisplayAlertAsync("Delete this entry?", original.Name, "Delete", "Cancel"))
            {
                diary.Delete(original);
                await Navigation.PopToRootAsync();
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("The entry could not be deleted. Try again.");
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
}
