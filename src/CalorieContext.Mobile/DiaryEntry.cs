using System.Globalization;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum EntryDestination { Diary, Draft }

internal readonly record struct Nutrition(double? Calories, double? Protein, double? Carbs, double? Fat)
{
    [System.Text.Json.Serialization.JsonInclude]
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
    public CatalogSource? CatalogSource { get; init; }
    public string? CatalogCategory { get; init; }
    public string? CatalogDrink { get; init; }
    public string? Ingredients { get; init; }
    public double? Oxalate { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Corrections { get; init; }
    public double? VitaminC { get; init; }
    public double? VitaminB12 { get; init; }
    public double? TotalFolate { get; init; }
    public double? Copper { get; init; }
    public double? Manganese { get; init; }
    public ServingMeasurements? ServingMeasurements { get; init; }
    public string? RecipeIngredientServing { get; init; }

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
        CatalogSource = CatalogSource,
        CatalogCategory = CatalogCategory,
        CatalogDrink = CatalogDrink,
        Ingredients = Ingredients,
        Oxalate = Oxalate * factor,
        Corrections = Corrections,
        VitaminC = VitaminC * factor,
        VitaminB12 = VitaminB12 * factor,
        TotalFolate = TotalFolate * factor,
        Copper = Copper * factor,
        Manganese = Manganese * factor,
        ServingMeasurements = ServingMeasurements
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
    // Only draft rows may reserve a prepared batch. This link never travels with diary nutrition.
    internal string? LeftoverId { get; init; }
    public bool HasLeftover => LeftoverId is not null;
    public bool CanSwap => !HasLeftover;

    public string? PortionDescription => Grams is double grams ? $"{grams:0.##} g"
        : (HasLeftover || Nutrition.Details.RecipeId is not null) && Quantity is double servings
            ? Recipe.DescribeServings(servings) : DescribeServing(Serving, Quantity);

    // The diary contains totals for the portion eaten, not the current library's
    // per-serving values. Always resize from this snapshot, including corrections.
    internal DiaryEntry? WithPortion(double amount, PortionUnit unit)
    {
        if (HasLeftover || !Enum.IsDefined(unit) || ServingMeasurements.PositiveAmount(amount) is null)
            return null;
        var basis = ScanPortion.Ingredient(this);
        if (unit == basis.Unit && amount == basis.Amount)
            return this; // Preserve even an older manual entry with no portion metadata.
        if (basis.ForPortion(amount, unit) is not { } resized || !Recipe.HasFiniteAmounts(resized.Nutrition))
            return null;

        return this with
        {
            Grams = resized.UsesGrams ? amount : null,
            Quantity = resized.UsesGrams ? null : amount,
            Serving = resized.UsesGrams ? Serving : Serving ?? "1 serving",
            Nutrition = resized.Nutrition
        };
    }

    internal static DiaryEntry FromLibraryServing(DateOnly day, string meal, string name, string serving, Nutrition perServing,
        double amount, PortionUnit unit)
    {
        var measurements = perServing.Details.ServingMeasurements.GetValueOrDefault();
        var servings = measurements.Convert(amount, unit, PortionUnit.Servings)
            ?? throw new ArgumentOutOfRangeException(nameof(amount), "Enter a positive portion in a supported unit.");
        bool byWeight = unit == PortionUnit.Grams;
        return new DiaryEntry(0, day, meal, name, byWeight ? amount : null, null, perServing.Scale(servings))
        {
            Serving = serving,
            Quantity = byWeight ? null : amount
        };
    }

    internal static string? DescribeServing(string? serving, double? quantity) => (serving, quantity) switch
    {
        ("1 serving", double count) => Recipe.DescribeServings(count),
        (string label, 1) => label,
        (string label, double amount) => $"{amount:0.##} × {label}",
        _ => null
    };

    public bool HasPortion => Grams.HasValue || (Serving is not null && Quantity.HasValue);
    public bool HasRecipe => Nutrition.Details.RecipeId is not null;
    public string Description => PortionDescription is string portion ? $"{Meal} · {portion}" : Meal;
    public string Energy => Nutrition.FormatCalories(Nutrition.Calories);
    internal string? SourceName => Nutrition.Details.ProductSource?.Label ?? (FoodId.HasValue
        ? (Nutrition.Details.CatalogSource ?? CatalogSource.UsdaSrLegacy).Label()
        : Nutrition.Details.CustomFoodId is not null ? "Custom Foods"
        : Nutrition.Details.RecipeId is not null ? "Recipe" : null);
    public bool IsProblemFood { get; init; }
}
