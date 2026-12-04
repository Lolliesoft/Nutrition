using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class EntryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly CatalogFood? food;
    private readonly DiaryEntry? original;
    private bool RequiresCalories => original is null || original.Nutrition.Calories.HasValue;
    private bool saving;

    internal EntryPage(DiaryStore diary, DateOnly day, CatalogFood? food = null, DiaryEntry? original = null)
    {
        this.diary = diary;
        this.day = day;
        this.food = food;
        this.original = original;
        InitializeComponent();

        Title = original is null ? "Log food" : "Edit entry";
        MealPicker.ItemsSource = original is not null && !DiaryEntry.Meals.Contains(original.Meal)
            ? DiaryEntry.Meals.Append(original.Meal).ToArray()
            : DiaryEntry.Meals.ToArray();
        MealPicker.SelectedItem = original?.Meal ?? DiaryEntry.Meals[0];
        DeleteButton.IsVisible = original is not null;

        if (food is not null)
        {
            CatalogFields.IsVisible = true;
            FoodName.Text = food.Name;
            Portion.Text = (original?.Grams ?? 100).ToString(CultureInfo.CurrentCulture);
        }
        else
        {
            ManualFields.IsVisible = true;
            FoodName.IsVisible = false;
            if (original is not null)
            {
                NameInput.MaxLength = Math.Max(NameInput.MaxLength, original.Name.Length);
                ImportedPortion.Text = original.PortionDescription;
                ImportedPortion.IsVisible = original.Serving is not null;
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
        if (food is null || !TryAmount(e.NewTextValue, out var grams) || grams <= 0)
        {
            Preview.Text = string.Empty;
            return;
        }
        var portion = CatalogNutrition(food, grams);
        Preview.Text = $"{Nutrition.FormatCalories(portion.Calories)}\nProtein {Nutrition.FormatGrams(portion.Protein)} · Carbs {Nutrition.FormatGrams(portion.Carbs)} · Fat {Nutrition.FormatGrams(portion.Fat)}";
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
            if (!TryAmount(Portion.Text, out var grams) || grams <= 0)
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
            entry = new(id, day, meal, name, original?.Grams, original?.FoodId, new Nutrition(calories, protein, carbs, fat))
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

    private static bool TryAmount(string? text, out double value)
    {
        const NumberStyles styles = NumberStyles.AllowDecimalPoint;
        text = text?.Trim();
        return (double.TryParse(text, styles, CultureInfo.CurrentCulture, out value)
                || double.TryParse(text, styles, CultureInfo.InvariantCulture, out value))
            && EnergyBalance.Known(value) is >= 0;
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
        if (!TryAmount(text, out var amount))
            return false;

        value = amount;
        return true;
    }
}
