using System.Text.RegularExpressions;

namespace CalorieContext.Core;

public static partial class FoodSafety
{
    public static HealthReference CeliacSource { get; } = new("NIDDK · Eating and nutrition for celiac disease",
        "https://www.niddk.nih.gov/health-information/digestive-diseases/celiac-disease/eating-diet-nutrition");
    private static readonly HealthReference GlutenFreeLabelSource = new("FDA · Gluten-free food labeling",
        "https://www.fda.gov/food/nutrition-food-labeling-and-critical-foods/questions-and-answers-gluten-free-food-labeling-final-rule");
    private static readonly HealthReference CaffeineSource = new("FDA · Caffeine sources and effects",
        "https://www.fda.gov/consumers/consumer-updates/spilling-beans-how-much-caffeine-too-much");

    private static readonly Regex GlutenGrain = Words(@"whole\s+wheat|wheat\s+(?:flour|berries|germ|bran|protein)|barley(?:\s+malt)?|rye(?:\s+flour)?|triticale|spelt|durum|gluten");
    private static readonly Regex Wheat = Words(@"wheat(?![\s\p{Pd}]+(?:starch|grass)\b)");
    private static readonly Regex GlutenContact = Words(@"wheat|barley|rye|triticale|spelt|durum|gluten");
    private static readonly Regex WheatStarch = Words(@"wheat[\s\p{Pd}]+starch");
    private static readonly Regex MaltIngredient = Words(@"(?<!rice\s)(?<!corn\s)(?<!sorghum\s)(?<!millet\s)malt\s+(?:extract|syrup|vinegar|flavou?ring)");
    private static readonly Regex Oats = Words(@"oats?|oatmeal");
    private static readonly Regex CaffeineIngredient = Words(@"caffeine(?:\s+anhydrous)?|guaran[aá](?:\s+seed)?(?:\s+extract)?");

    private static readonly IngredientRule PartiallyHydrogenated = new(IngredientWatch.None, "Partially hydrogenated oil listed",
        Words(@"partially[\s\p{Pd}]+hydrogenated(?:[\s\p{Pd}]+[\p{L}/&-]+){0,7}\s+(?:oils?|fats?|shortening)|(?:oils?|fats?|shortening)[\s|]*\([^)]{0,160}?\bpartially[\s\p{Pd}]+hydrogenated"),
        "Partially hydrogenated fats can contain industrial trans fat, which increases heart disease risk. The amount is unknown. Check the current package for the product's formula.",
        new("FDA · Trans fat and partially hydrogenated oils", "https://www.fda.gov/food/food-additives-petitions/trans-fat"));

    public static FoodSafetyAlert? CheckGlutenLabel(FoodHealthEvidence label)
    {
        var (ingredients, advisory) = IngredientLabel(label);
        return CheckGluten(ingredients, advisory);
    }

    private static FoodSafetyAlert? CheckGluten(string? ingredients, string? advisory)
    {
        string? wheatStarch = ingredients is not null ? ListedIngredient(WheatStarch, ingredients) : null;
        string? grain = ingredients is not null ? ListedIngredient(GlutenGrain, ingredients) ??
            (wheatStarch is null ? ListedIngredient(Wheat, ingredients) : null) : null;
        if (grain is not null)
            return new("Celiac disease · Gluten source listed", $"Ingredient label shows “{grain}”.",
                "Gluten triggers an immune reaction that can damage the small intestine in people with celiac disease. Verify the current package and follow your gluten-free plan.",
                true, CeliacSource);

        if (advisory is not null && ListedIngredient(GlutenContact, advisory) is string crossContact)
            return new("Celiac disease · Possible gluten cross-contact", $"The label's advisory mentions “{crossContact}”.",
                "The label describes possible contact during production. Check the current package's gluten-free information.", true, CeliacSource);

        if (ingredients is null) return null;
        if (wheatStarch is not null)
            return new("Celiac disease · Verify wheat starch", $"Ingredient list shows “{wheatStarch}”.",
                "Some processed wheat starch can meet U.S. gluten-free labeling requirements. Check the current package for its gluten-free claim and the statement about how the wheat was processed.",
                true, GlutenFreeLabelSource);
        if (ListedIngredient(MaltIngredient, ingredients) is string malt)
            return new("Celiac disease · Verify malt source", $"Ingredient list shows “{malt}”.",
                "Malt can be made from barley, which contains gluten. Verify the grain source on the current package.", true, GlutenFreeLabelSource);
        if (ListedIngredient(Oats, ingredients) is string oats)
            return new("Celiac disease · Check oats for gluten-free labeling", $"Ingredient list shows “{oats}”.",
                "Oats can come into contact with gluten-containing grains during processing. Check for gluten-free oats on the current package.", true, CeliacSource);
        return null;
    }

    private static FoodSafetyAlert? CheckCaffeine(string? ingredients, FoodHealthEvidence label)
    {
        string evidence;
        if (ingredients is not null && ListedIngredient(CaffeineIngredient, ingredients) is string source)
            evidence = $"Ingredient list shows “{source}”.";
        else if (label.FromCatalogIdentity && label.Ingredients is "coffee" or "tea")
            evidence = $"Catalog identifies regular brewed {label.Ingredients}.";
        else
            return null;

        return new("Caffeine source · Sleep", evidence,
            "Caffeine can interfere with sleep. The amount in this portion is unknown. Check the package or ask the seller for the amount, and consider how close the serving is to bedtime.",
            true, CaffeineSource);
    }
}
