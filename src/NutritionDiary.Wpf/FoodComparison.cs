using System.Globalization;

namespace NutritionDiary.Wpf;

internal sealed record FoodComparisonRow(string Nutrient, string Selected, string Alternative, string Change);

internal static class FoodComparison
{
    private static readonly DiaryNutrient[] Metrics = DiaryNutrient.All.Where(nutrient => nutrient.Key != "oxalate").ToArray();

    internal static Nutrients? Portion(Food food, Nutrients reference, double? amount)
    {
        if (amount is not double value || !double.IsFinite(food.Reference) || food.Reference <= 0) return null;
        double factor = value / food.Reference;
        if (!double.IsFinite(factor) || factor <= 0) return null;
        var scaled = reference.Scale(factor);
        return scaled.IsFinite ? scaled : null;
    }

    internal static IReadOnlyList<FoodComparisonRow> Rows(Nutrients? selected, Nutrients? alternative)
    {
        var leftValues = selected?.DiaryValues();
        var rightValues = alternative?.DiaryValues();
        return Metrics.Select(metric =>
        {
            double? left = leftValues?[metric.Index];
            double? right = rightValues?[metric.Index];
            bool leftAvailable = metric.Key == "carbs" && selected?.Sources?.AvailableCarbohydrate is not null;
            bool rightAvailable = metric.Key == "carbs" && alternative?.Sources?.AvailableCarbohydrate is not null;
            string change = (left, right) switch
            {
                (double, double) when leftAvailable != rightAvailable => "Different basis",
                (double a, double b) => Difference(b - a),
                _ => "—"
            };
            return new FoodComparisonRow(metric.Label, Amount(left, leftAvailable), Amount(right, rightAvailable), change);
        }).ToArray();
    }

    private static string Amount(double? value, bool available) => DiaryNutrient.Format(value) +
        (value.HasValue && available ? " (available)" : "");

    private static string Difference(double change) => double.IsFinite(change)
        ? Math.Round(change, 2).ToString("+0.##;-0.##;0", CultureInfo.CurrentCulture)
        : "—";
}
