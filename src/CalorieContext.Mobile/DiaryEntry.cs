using System.Globalization;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum EntryDestination { Diary, Draft }

internal readonly record struct Nutrition(double? Calories, double? Protein, double? Carbs, double? Fat)
{
    internal NutritionDetails Details { get; init; }

    internal Nutrition ForGrams(double grams) => Scale(grams / 100);

    internal Nutrition Scale(double factor) =>
        new(Calories * factor, Protein * factor, Carbs * factor, Fat * factor)
        {
            Details = Details.Scale(factor)
        };

    internal static Nutrition Total(IReadOnlyList<DiaryEntry> entries) => new(
        SumKnown(entries.Select(entry => entry.Nutrition.Calories)),
        SumKnown(entries.Select(entry => entry.Nutrition.Protein)),
        SumKnown(entries.Select(entry => entry.Nutrition.Carbs)),
        SumKnown(entries.Select(entry => entry.Nutrition.Fat)));

    private static double? SumKnown(IEnumerable<double?> amounts)
    {
        double total = 0;
        foreach (var amount in amounts)
        {
            if (amount is not double known)
                return null;

            total += known;
        }
        return total;
    }

    internal static string FormatGrams(double? amount) => amount is double known ? $"{known:0.#} g" : "—";
    internal static string FormatCalories(double? amount) => amount is double known ? $"{known:0.#} kcal" : "—";

    internal static bool TryParseAmount(string? text, out double value)
    {
        const NumberStyles styles = NumberStyles.AllowDecimalPoint;
        text = text?.Trim();
        return (double.TryParse(text, styles, CultureInfo.CurrentCulture, out value)
                || double.TryParse(text, styles, CultureInfo.InvariantCulture, out value))
            && EnergyBalance.Known(value) is >= 0;
    }

    internal static bool TryParseOptionalAmount(string? text, double? original, out double? value)
    {
        if (original is double unchanged && text == unchanged.ToString(CultureInfo.CurrentCulture))
        {
            value = unchanged;
            return true;
        }
        value = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!TryParseAmount(text, out var amount))
            return false;

        value = amount;
        return true;
    }
}

internal readonly record struct NutritionDetails(
    double? SaturatedFat, double? TransFat, double? Cholesterol, double? Sodium, double? Fiber, double? TotalSugars,
    double? AddedSugars, double? VitaminD, double? Calcium, double? Iron, double? Potassium, double? Phosphorus,
    double? Magnesium = null, double? Zinc = null, double? Selenium = null)
{
    internal const int IngredientTextLimit = 4000;
    public ProductProvenance? ProductSource { get; init; }
    public string? CustomFoodId { get; init; }
    public string? RecipeId { get; init; }
    public string? CatalogCategory { get; init; }
    public string? CatalogDrink { get; init; }
    public string? Ingredients { get; init; }
    public double? Oxalate { get; init; }

    internal static string? NormalizeIngredients(string? value) =>
        value?.Trim() is { Length: > 0 and <= IngredientTextLimit } text
        && text.ToUpperInvariant() is not ("N/A" or "NOT AVAILABLE" or "UNKNOWN") ? text : null;

    internal NutritionDetails Scale(double factor) => new(
        SaturatedFat * factor, TransFat * factor, Cholesterol * factor, Sodium * factor, Fiber * factor,
        TotalSugars * factor, AddedSugars * factor, VitaminD * factor, Calcium * factor, Iron * factor,
        Potassium * factor, Phosphorus * factor, Magnesium * factor, Zinc * factor, Selenium * factor)
    {
        ProductSource = ProductSource,
        CustomFoodId = CustomFoodId,
        RecipeId = RecipeId,
        CatalogCategory = CatalogCategory,
        CatalogDrink = CatalogDrink,
        Ingredients = Ingredients,
        Oxalate = Oxalate * factor
    };
}

internal sealed record DiaryEntry(long Id, DateOnly Day, string Meal, string Name, double? Grams,
    int? FoodId, Nutrition Nutrition)
{
    internal const string UsdaSource = "USDA · SR Legacy";

    internal static IReadOnlyList<string> Meals { get; } =
        ["Breakfast", "Morning snack", "Lunch", "Afternoon snack", "Dinner", "Evening snack", "Snacks"];

    internal static string[] MealChoices(IEnumerable<DiaryEntry>? entries, params string[] additional) =>
        Meals.Concat(entries?.Select(entry => entry.Meal) ?? []).Concat(additional).Distinct(StringComparer.Ordinal).ToArray();

    internal string? Serving { get; init; }
    internal double? Quantity { get; init; }

    public string? PortionDescription => Grams is double grams ? $"{grams:0.##} g"
        : Nutrition.Details.RecipeId is not null && Quantity is double servings
            ? Recipe.DescribeServings(servings) : DescribeServing(Serving, Quantity);

    internal static string? DescribeServing(string? serving, double? quantity) => (serving, quantity) switch
    {
        (string label, 1) => label,
        (string label, double amount) => $"{amount:0.##} × {label}",
        _ => null
    };

    public bool HasPortion => Grams.HasValue || (Serving is not null && Quantity.HasValue);
    public string Description => PortionDescription is string portion ? $"{Meal} · {portion}" : Meal;
    public string Energy => Nutrition.FormatCalories(Nutrition.Calories);
    internal string? SourceName => Nutrition.Details.ProductSource?.Label ?? (FoodId.HasValue ? UsdaSource
        : Nutrition.Details.CustomFoodId is not null ? "Custom Foods"
        : Nutrition.Details.RecipeId is not null ? "Recipe" : null);
    public bool IsProblemFood { get; init; }
}
