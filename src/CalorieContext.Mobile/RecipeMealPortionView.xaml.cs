using System.Globalization;

namespace CalorieContext.Mobile;

public partial class RecipeMealPortionView : ContentView
{
    private readonly Recipe recipe;
    private readonly Nutrition batch;
    private readonly double initialServings;

    internal RecipeMealPortionView(Recipe recipe, Nutrition batch, DateOnly day, string[] meals, string meal,
        double servings, int number)
    {
        this.recipe = recipe;
        this.batch = batch;
        initialServings = servings;
        InitializeComponent();

        DateButton.AutomationId = $"RecipePlanDate{number}";
        MealPicker.AutomationId = $"RecipePlanMeal{number}";
        Amount.AutomationId = $"RecipePlanServings{number}";
        Energy.AutomationId = $"RecipePlanCalories{number}";
        RemoveButton.AutomationId = $"RemoveRecipePlanMeal{number}";
        SemanticProperties.SetDescription(MealPicker, $"Meal for portion {number}");
        SemanticProperties.SetDescription(Amount, $"Servings for portion {number}");
        SemanticProperties.SetDescription(RemoveButton, $"Remove planned meal {number}");

        Day = day;
        MealPicker.ItemsSource = meals;
        MealPicker.SelectedItem = meal;
        string text = servings.ToString(CultureInfo.CurrentCulture);
        Amount.MaxLength = Math.Max(Amount.MaxLength, text.Length);
        Amount.Text = text;
        SelectDay(day);
    }

    internal DateOnly Day { get; private set; }
    internal string? Meal => MealPicker.SelectedItem as string;
    internal DiaryEntry? Draft { get; private set; }

    internal event Action<RecipeMealPortionView>? DateRequested;
    internal event Action<RecipeMealPortionView>? RemoveRequested;
    internal event Action? PortionChanged;

    internal void SelectDay(DateOnly day)
    {
        Day = day;
        DateButton.Text = day.ToString("MMM d, yyyy", CultureInfo.CurrentCulture) + "  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose meal date, {day:D}");
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        Draft = MealPicker.SelectedItem is string meal
            && ServingMeasurements.TryReadAmount(Amount.Text, initialServings, out var quantity) && quantity is double servings
            ? recipe.ForPlannedMeal(Day, meal, batch, servings) : null;

        Energy.Text = Nutrition.FormatCalories(Draft?.Nutrition.Calories);
        Macros.Text = Draft is { Nutrition: var nutrition }
            ? $"Protein {Nutrition.FormatGrams(nutrition.Protein)} · Carbs {Nutrition.FormatGrams(nutrition.Carbs)} · Fat {Nutrition.FormatGrams(nutrition.Fat)}"
            : "Enter a valid number of servings.";
        PortionChanged?.Invoke();
    }

    private void AmountChanged(object? sender, TextChangedEventArgs e) => UpdatePreview();

    private void MealChanged(object? sender, EventArgs e) => UpdatePreview();

    private void DateClicked(object? sender, EventArgs e) => DateRequested?.Invoke(this);

    private void RemoveClicked(object? sender, EventArgs e) => RemoveRequested?.Invoke(this);
}
