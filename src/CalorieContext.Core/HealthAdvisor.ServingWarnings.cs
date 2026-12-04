using System.Text.RegularExpressions;

namespace CalorieContext.Core;

public sealed record NutritionWarning(string Nutrient, string Amount, double DailyValueFraction)
{
    public string Summary => $"High {Nutrient} · {Amount} · {DailyValueFraction:P0} FDA DV";
}

public static partial class HealthAdvisor
{
    private static readonly Regex RefluxIngredients = new(
        @"\b(?:caffeine|coffee|cocoa|chocolate|peppermint|spearmint|tomato(?:es)?|citrus|(?:orange|lemon|lime|grapefruit)\s+juice|(?:chili|chile)\s+(?:peppers?|powder)|cayenne|jalape[nñ]os?|hot\s+sauce)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> LactoseIngredients = new(StringComparer.OrdinalIgnoreCase)
    {
        "lactose", "milk", "whole milk", "skim milk", "reduced fat milk", "low fat milk", "nonfat milk",
        "non-fat milk", "dry milk", "dry milk solids", "nonfat dry milk", "milk powder", "milk solids",
        "condensed milk", "sweetened condensed milk", "evaporated milk", "buttermilk", "whey", "whey powder", "cream"
    };

    public static IReadOnlyList<NutritionWarning> ServingWarnings(HealthNutrition portion)
    {
        var warnings = new List<NutritionWarning>();
        Add("sodium", "mg", portion.Sodium, 2300);
        Add("saturated fat", "g", portion.SaturatedFat, 20);
        Add("added sugar", "g", portion.AddedSugars, 50);
        return warnings;

        void Add(string nutrient, string unit, double? value, double dailyValue)
        {
            if (Known(value) && value!.Value >= dailyValue * 0.20)
                warnings.Add(new(nutrient, PortionAmount(value.Value, unit), value.Value / dailyValue));
        }
    }

    private static string? FindLactoseIngredient(string? ingredients) => ingredients?
        .Split([',', ';', '(', ')', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .FirstOrDefault(LactoseIngredients.Contains);
}
