using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record NutritionFact(string Name, string Unit, Func<Nutrition, double?> Read,
    double? DailyValue = null, bool Emphasis = false, int Indent = 0)
{
    // FDA Daily Value reference amounts for the U.S. Nutrition Facts label.
    internal static readonly NutritionFact[] Main =
    [
        new("Total Fat", "g", n => n.Fat, 78, Emphasis: true),
        new("Saturated Fat", "g", n => n.Details.SaturatedFat, 20, Indent: 1),
        new("Trans Fat", "g", n => n.Details.TransFat, Indent: 1),
        new("Cholesterol", "mg", n => n.Details.Cholesterol, 300, Emphasis: true),
        new("Sodium", "mg", n => n.Details.Sodium, 2300, Emphasis: true),
        new("Total Carbohydrate", "g", n => n.Carbs, 275, Emphasis: true),
        new("Dietary Fiber", "g", n => n.Details.Fiber, 28, Indent: 1),
        new("Total Sugars", "g", n => n.Details.TotalSugars, Indent: 1),
        new("Added Sugars", "g", n => n.Details.AddedSugars, 50, Indent: 2),
        new("Protein", "g", n => n.Protein, Emphasis: true)
    ];

    internal static readonly NutritionFact[] VitaminsAndMinerals =
    [
        new("Vitamin D", "mcg", n => n.Details.VitaminD, 20),
        new("Calcium", "mg", n => n.Details.Calcium, 1300),
        new("Iron", "mg", n => n.Details.Iron, 18),
        new("Potassium", "mg", n => n.Details.Potassium, 4700),
        new("Phosphorus", "mg", n => n.Details.Phosphorus, 1250),
        new("Magnesium", "mg", n => n.Details.Magnesium, 420),
        new("Zinc", "mg", n => n.Details.Zinc, 11),
        new("Selenium", "mcg", n => n.Details.Selenium, 55)
    ];

    internal (string Amount, string Percent) Format(Nutrition? portion)
    {
        if (portion is not Nutrition nutrition || Read(nutrition) is not double amount)
            return ("—", "");

        string percent = "";
        if (DailyValue is double reference && amount >= 0)
        {
            double fraction = amount / reference;
            percent = fraction is > 0 and < 0.01 ? "<1%" : fraction.ToString("0%", CultureInfo.CurrentCulture);
        }
        return ($"{FormatNumber(amount)} {Unit}", percent);
    }

    internal static string FormatNumber(double? amount) => amount?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";
}
