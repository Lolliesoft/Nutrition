using System.Text.RegularExpressions;

namespace CalorieContext.Core;

public static partial class HealthAdvisor
{
    private static readonly (FoodAllergens Allergen, string Label, Regex Ingredients)[] AllergenRules =
    [
        (FoodAllergens.Milk, "Milk", FoodSafety.Words(@"casein(?:ates?)?|whey|buttermilk|milkfat|ghee|lactalbumin|lactoglobulin|(?<!coconut\s)(?<!almond\s)(?<!soy\s)(?<!soya\s)(?<!oat\s)(?<!rice\s)(?<!cashew\s)(?<!pea\s)(?<!hemp\s)(?<!flax\s)(?<!macadamia\s)(?<!pistachio\s)(?<!hazelnut\s)(?<!plant\s)milk(?!\s+(?:thistle|substitute|alternatives?))(?:\s+(?:proteins?|solids|powder))?")),
        (FoodAllergens.Egg, "Egg", FoodSafety.Words(@"eggs?(?:\s+(?:whites?|yolks?|solids|powder))?|albumen|ovalbumin")),
        (FoodAllergens.Fish, "Fish", FoodSafety.Words(@"fish|anchov(?:y|ies)|sardines?|salmon|tuna|cod|trout|tilapia|haddock|pollock|herring|mackerel|flounder|halibut|catfish|snapper|sea\s+bass|bonito")),
        (FoodAllergens.Crustaceans, "Crustacean shellfish", FoodSafety.Words(@"crustaceans?|shrimp|prawns?|crabs?|lobsters?|crayfish|crawfish|langoustines?|krill")),
        (FoodAllergens.TreeNuts, "Tree nuts", FoodSafety.Words(@"tree\s+nuts?|almonds?|walnuts?|brazil\s+nuts?|cashews?|hazelnuts?|filberts?|macadamias?|pecans?|pine\s+nuts?|pi[ñn]ons?|pistachios?")),
        (FoodAllergens.Peanut, "Peanut", FoodSafety.Words(@"peanuts?|groundnuts?")),
        (FoodAllergens.Wheat, "Wheat", FoodSafety.Words(@"wheat|durum|spelt|triticale")),
        (FoodAllergens.Soy, "Soy", FoodSafety.Words(@"soya?|soy\s*beans?|edamame|tofu")),
        (FoodAllergens.Sesame, "Sesame", FoodSafety.Words(@"sesame|tahini|benne|gingelly"))
    ];

    private static (string[] Declared, string[] Advisory) CheckAllergens(FoodAllergens selected, string? ingredients, string? advisory)
    {
        List<string> declaredMatches = [], advisoryMatches = [];
        foreach (var (allergen, label, pattern) in AllergenRules)
        {
            if (!selected.HasFlag(allergen)) continue;
            if (FoodSafety.ListedIngredient(pattern, ingredients) is string declared)
                declaredMatches.Add($"{label} (“{declared}”)");
            else if (FoodSafety.ListedIngredient(pattern, advisory) is string possible)
                advisoryMatches.Add($"{label} (“{possible}”)");
        }
        return ([.. declaredMatches], [.. advisoryMatches]);
    }
}
