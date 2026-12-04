using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed record FoodLabel(double? AddedSugars, string? Ingredients, HealthReference? Source = null)
{
    public double? Potassium { get; init; }
    public double? Phosphorus { get; init; }
}

internal sealed record FoodHealthFacts(Nutrients Nutrition, FoodHealthEvidence Evidence)
{
    // Values are total oxalate in mg per 100 g of the matching raw or boiled food, from Table 2.
    private static readonly HealthReference OxalateStudy = new("Savage et al. · Oxalate measurements, Table 2",
        "https://doi.org/10.1006/jfca.2000.0879");

    private static readonly HealthReference CocaColaCan = new("Coca-Cola Original · U.S. 12 fl oz can label",
        "https://eatingsmartbeingactive.colostate.edu/wp-content/uploads/2023/08/12-oz-can-1.pdf#page=2");

    private static readonly HealthReference UsdaBrandedLabel = new("USDA FoodData Central · Branded Foods",
        "https://fdc.nal.usda.gov/GBFPD_Documentation/");
    private static readonly NutrientSource ManualLabel = new("Package label entered by you");

    private static readonly Dictionary<string, double> OxalatePer100Grams = new(StringComparer.OrdinalIgnoreCase)
    {
        ["spinach, raw"] = 329.6,
        ["spinach, boiled, drained, no salt"] = 154.8,
        ["spinach, cooked, boiled, drained, without salt"] = 154.8,
        ["rhubarb, raw"] = 986.7,
        ["beets, raw"] = 45.6,
        ["broccoli, raw"] = 16.1,
        ["broccoli, boiled, drained, no salt"] = 10.1,
        ["broccoli, cooked, boiled, drained, without salt"] = 10.1,
        ["carrots, raw"] = 35.6,
        ["carrots, boiled, drained, no salt"] = 32.3,
        ["carrots, cooked, boiled, drained, without salt"] = 32.3,
        ["parsnips, raw"] = 12.0,
        ["parsnips, boiled, drained, no salt"] = 10.5,
        ["parsnips, cooked, boiled, drained, without salt"] = 10.5
    };

    private static readonly Dictionary<string, string> PlainFoods = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Milk: Cow, Fat-Free, Skim"] = "milk",
        ["Milk: Cow, Light or Low-Fat (1% fat)"] = "milk",
        ["Milk: Cow, Reduced-Fat (2% fat)"] = "milk",
        ["Milk: Cow, Whole, Full-Fat (3.25% fat)"] = "milk",
        ["Coffees: Brewed, Percolated"] = "coffee",
        ["Teas: Regular (bag, loose, instant), brewed, no milk or sugar"] = "tea",
        ["Beverages, coffee, brewed, breakfast blend"] = "coffee",
        ["Beverages, coffee, brewed, prepared with tap water"] = "coffee",
        ["Beverages, coffee, brewed, espresso, restaurant-prepared"] = "coffee",
        ["Coffee, brewed"] = "coffee",
        ["Iced Coffee, brewed"] = "coffee",
        ["Beverages, tea, green, brewed, regular"] = "tea",
        ["Beverages, tea, black, brewed, prepared with tap water"] = "tea",
        ["Beverages, tea, black, brewed, prepared with distilled water"] = "tea",
        ["Beverages, tea, Oolong, brewed"] = "tea"
    };

    public static FoodHealthFacts For(Food food, FoodLabel? userLabel, FoodLabel? catalogLabel = null)
    {
        var knownLabel = MatchingLabel(food);
        double? oxalate = EstimateOxalate(food);
        string? reportedIngredients = userLabel?.Ingredients ?? food.Ingredients ?? knownLabel?.Ingredients;
        var ingredientSource = userLabel?.Ingredients is not null ? userLabel.Source
            : food.Ingredients is not null ? UsdaBrandedLabel : knownLabel?.Source;
        string? plainFood = reportedIngredients is null && food.Kind == "Generic" ? PlainFoods.GetValueOrDefault(food.Name) : null;
        var catalogSource = catalogLabel?.Source is HealthReference record ? new NutrientSource(record.Title, record.Url) : null;
        var sources = new NutrientSources(
            userLabel?.AddedSugars is not null ? ManualLabel : catalogLabel?.AddedSugars is not null ? catalogSource
                : knownLabel?.Source is HealthReference label ? new(label.Title, label.Url) : food.Nutrition.Sources?.AddedSugars,
            userLabel?.Potassium is not null ? ManualLabel : catalogLabel?.Potassium is not null ? catalogSource : food.Nutrition.Sources?.Potassium,
            userLabel?.Phosphorus is not null ? ManualLabel : catalogLabel?.Phosphorus is not null ? catalogSource : food.Nutrition.Sources?.Phosphorus)
        {
            AvailableCarbohydrate = food.IsAfcd && food.Nutrition.Carbs.HasValue
                ? catalogSource ?? new(Food.AfcdSource)
                : food.Nutrition.Sources?.AvailableCarbohydrate
        };
        return new(food.Nutrition with
        {
            AddedSugars = userLabel?.AddedSugars ?? catalogLabel?.AddedSugars ?? knownLabel?.AddedSugars ?? food.Nutrition.AddedSugars,
            Potassium = userLabel?.Potassium ?? catalogLabel?.Potassium ?? food.Nutrition.Potassium,
            Phosphorus = userLabel?.Phosphorus ?? catalogLabel?.Phosphorus ?? food.Nutrition.Phosphorus,
            Sources = sources is { AddedSugars: null, Potassium: null, Phosphorus: null, AvailableCarbohydrate: null }
                ? null : sources,
            Oxalate = oxalate ?? food.Nutrition.Oxalate
        }, new(reportedIngredients ?? plainFood, ingredientSource, oxalate is not null ? OxalateStudy : null, plainFood is not null)
        {
            FromUserLabel = userLabel?.Ingredients is not null
        });
    }

    private static double? EstimateOxalate(Food food)
    {
        if (food.Kind != "Generic" || !food.Unit.Equals("g", StringComparison.OrdinalIgnoreCase) ||
            !double.IsFinite(food.Reference) || food.Reference <= 0) return null;

        string name = food.Name[(food.Name.LastIndexOf(':') + 1)..].Trim()
            .Replace(", edible portion", "", StringComparison.OrdinalIgnoreCase)
            .Replace(",boiled", ", boiled", StringComparison.OrdinalIgnoreCase);
        return OxalatePer100Grams.TryGetValue(name, out double estimate) ? estimate * (food.Reference / 100) : null;
    }

    private static FoodLabel? MatchingLabel(Food food) => food.Kind == "Branded" &&
        ProductIdentity.Gtin(food.Barcode) == "00049000006346" && food.Unit.Equals("mL", StringComparison.OrdinalIgnoreCase) &&
        double.IsFinite(food.Reference) && food.Reference > 0
        ? new(39 * (food.Reference / 355), "Carbonated water, high fructose corn syrup, caramel color, phosphoric acid, natural flavors, caffeine", CocaColaCan)
        : null;
}
