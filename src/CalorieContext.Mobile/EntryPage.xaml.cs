using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class EntryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly CatalogFood? food;
    private readonly DiaryEntry? original;
    private NutrientCheckView? sodiumCheck;
    private NutrientCheckView? saturatedFatCheck;
    private bool RequiresCalories => original is null || original.Nutrition.Calories.HasValue;
    private bool saving;

    internal EntryPage(DiaryStore diary, DateOnly day, CatalogFood? food = null, DiaryEntry? original = null)
    {
        this.diary = diary;
        this.day = day;
        this.food = food;
        this.original = original;
        InitializeComponent();

        Title = original is not null ? "Edit entry" : food is not null ? "Food details" : "Log food";
        MealPicker.ItemsSource = original is not null && !DiaryEntry.Meals.Contains(original.Meal)
            ? DiaryEntry.Meals.Append(original.Meal).ToArray()
            : DiaryEntry.Meals.ToArray();
        MealPicker.SelectedItem = original?.Meal ?? DiaryEntry.Meals[0];
        DeleteButton.IsVisible = original is not null;
        if (original is null)
        {
            Grid.SetColumn(SaveButton, 0);
            Grid.SetColumnSpan(SaveButton, 2);
        }

        if (food is not null || original is not null)
            LoadHealthChecks();

        if (food is not null)
        {
            CatalogFields.IsVisible = true;
            PortionShortcuts.IsVisible = true;
            CatalogSource.IsVisible = true;
            Facts.IsVisible = true;
            FoodName.Text = food.Name;
            if (original is null)
                SaveButton.Text = "Add to diary";
            SetAmount(Portion, original?.Grams ?? 100);
        }
        else
        {
            ManualFields.IsVisible = true;
            Grid.SetColumn(MealFields, 0);
            Grid.SetColumnSpan(MealFields, 2);
            FoodHeading.IsVisible = original is not null;
            if (original is not null)
            {
                NameInput.MaxLength = Math.Max(NameInput.MaxLength, original.Name.Length);
                FoodName.Text = original.Name;
                Facts.IsVisible = true;
                Facts.ShowPortion(original.PortionDescription, original.Nutrition, previouslyLogged: true);
                UpdateHealthChecks(original.Nutrition.Details);
            }
            if (!RequiresCalories)
            {
                CaloriesLabel.Text = "Calories for this portion (kcal, optional)";
                SemanticProperties.SetDescription(CaloriesInput, "Calories for this portion in kilocalories, optional");
            }
            NameInput.Text = original?.Name;
            SetAmount(CaloriesInput, original?.Nutrition.Calories);
            SetAmount(ProteinInput, original?.Nutrition.Protein);
            SetAmount(CarbsInput, original?.Nutrition.Carbs);
            SetAmount(FatInput, original?.Nutrition.Fat);
        }
    }

    private void PortionChanged(object? sender, TextChangedEventArgs e)
    {
        if (food is null)
            return;

        bool valid = Nutrition.TryParseAmount(e.NewTextValue, out var grams) && grams > 0;
        Nutrition? nutrition = valid ? CatalogNutrition(food, grams) : null;
        SaveButton.IsEnabled = valid;
        Facts.ShowPortion(valid ? $"{NutritionFact.FormatNumber(grams)} g" : null, nutrition);
        UpdateHealthChecks(nutrition?.Details ?? default, valid);
        FormError.Text = "Enter a portion greater than zero grams.";
        FormError.IsVisible = !valid;
    }

    private void LoadHealthChecks()
    {
        HealthAdvisorSettings settings = default;
        IReadOnlyList<DiaryEntry>? entries = null;
        try
        {
            settings = diary.ReadHealthAdvisorSettings();
            if (settings.Sodium.Enabled || settings.SaturatedFat.Enabled)
                entries = diary.ReadDay(day);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            // Enabled checks can show that diary totals are unavailable while the food remains editable.
        }

        if (settings.Sodium.Enabled)
            sodiumCheck = AddCheck(AdvisorNutrient.Sodium, settings.Sodium.Target, entries);
        if (settings.SaturatedFat.Enabled)
            saturatedFatCheck = AddCheck(AdvisorNutrient.SaturatedFat, settings.SaturatedFat.Target, entries);

        HealthChecks.IsVisible = sodiumCheck is not null || saturatedFatCheck is not null;
    }

    private NutrientCheckView AddCheck(AdvisorNutrient nutrient, double? target, IReadOnlyList<DiaryEntry>? entries)
    {
        LoggedNutrient? logged = entries is null ? null : LoggedNutrient.ForDay(entries, nutrient, original?.Id);
        var view = new NutrientCheckView(nutrient, logged, target, day);
        HealthCheckRows.Add(view);
        return view;
    }

    private void UpdateHealthChecks(NutritionDetails portion, bool validPortion = true)
    {
        sodiumCheck?.Show(portion, validPortion);
        saturatedFatCheck?.Show(portion, validPortion);
    }

    private void ShortcutClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string grams })
        {
            Portion.Text = grams;
            Portion.Unfocus();
        }
    }

    private Nutrition CatalogNutrition(CatalogFood item, double grams) =>
        original is { Grams: double existingGrams } && existingGrams == grams
            ? original.Nutrition
            : item.Per100Grams.ForGrams(grams);

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || MealPicker.SelectedItem is not string meal)
            return;

        var id = original?.Id ?? 0;
        DiaryEntry entry;
        if (food is not null)
        {
            if (!Nutrition.TryParseAmount(Portion.Text, out var grams) || grams <= 0)
            {
                ShowError("Enter a portion greater than zero grams.");
                return;
            }
            entry = new(id, day, meal, food.Name, grams, food.Id, CatalogNutrition(food, grams));
        }
        else
        {
            var name = NameInput.Text?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowError("Enter a food name.");
                return;
            }
            if (!TryOptionalAmount(CaloriesInput.Text, original?.Nutrition.Calories, out var calories) || (RequiresCalories && calories is null))
            {
                ShowError("Enter a calorie amount of zero or more.");
                return;
            }
            if (!TryOptionalAmount(ProteinInput.Text, original?.Nutrition.Protein, out var protein)
                || !TryOptionalAmount(CarbsInput.Text, original?.Nutrition.Carbs, out var carbs)
                || !TryOptionalAmount(FatInput.Text, original?.Nutrition.Fat, out var fat))
            {
                ShowError("Enter zero or more grams for each macro, or leave its field blank.");
                return;
            }
            var nutrition = new Nutrition(calories, protein, carbs, fat)
            {
                Details = original?.Nutrition.Details ?? default
            };
            entry = new(id, day, meal, name, original?.Grams, original?.FoodId, nutrition)
            {
                Serving = original?.Serving,
                Quantity = original?.Quantity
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

    private static bool TryOptionalAmount(string? text, double? original, out double? value)
    {
        if (original is double unchanged && text == unchanged.ToString(CultureInfo.CurrentCulture))
        {
            value = unchanged;
            return true;
        }
        value = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!Nutrition.TryParseAmount(text, out var amount))
            return false;

        value = amount;
        return true;
    }
}
