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
    private bool saving;

    internal EntryPage(DiaryStore diary, DateOnly day, CatalogFood? food = null, DiaryEntry? original = null)
    {
        this.diary = diary;
        this.day = day;
        this.food = food;
        this.original = original;
        InitializeComponent();

        Title = original is null ? "Log food" : "Edit entry";
        MealPicker.ItemsSource = DiaryEntry.Meals.ToArray();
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
            NameInput.Text = original?.Name;
            CaloriesInput.Text = original?.Nutrition.Calories.ToString(CultureInfo.CurrentCulture);
            ProteinInput.Text = original?.Nutrition.Protein?.ToString(CultureInfo.CurrentCulture);
            CarbsInput.Text = original?.Nutrition.Carbs?.ToString(CultureInfo.CurrentCulture);
            FatInput.Text = original?.Nutrition.Fat?.ToString(CultureInfo.CurrentCulture);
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
        Preview.Text = $"{portion.Calories:0.#} kcal\nProtein {Nutrition.FormatGrams(portion.Protein)} · Carbs {Nutrition.FormatGrams(portion.Carbs)} · Fat {Nutrition.FormatGrams(portion.Fat)}";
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
            if (string.IsNullOrWhiteSpace(name) || !TryAmount(CaloriesInput.Text, out var calories))
            {
                ShowError("Enter a food name and a calorie amount of zero or more.");
                return;
            }
            if (!TryOptionalAmount(ProteinInput.Text, out var protein) || !TryOptionalAmount(CarbsInput.Text, out var carbs)
                || !TryOptionalAmount(FatInput.Text, out var fat))
            {
                ShowError("Enter zero or more grams for each macro, or leave its field blank.");
                return;
            }
            entry = new(id, day, meal, name, original?.Grams, original?.FoodId, new Nutrition(calories, protein, carbs, fat));
        }

        saving = true;
        try
        {
            diary.Save(entry);
            await Navigation.PopToRootAsync();
        }
        catch (SqliteException)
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
        catch (SqliteException)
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

    private static bool TryOptionalAmount(string? text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!TryAmount(text, out var amount))
            return false;

        value = amount;
        return true;
    }
}
