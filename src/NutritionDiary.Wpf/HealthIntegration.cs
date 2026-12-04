using System.Text.Json;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal static class HealthIntegration
{
    public static HealthNutrition Convert(Nutrients nutrients, FoodHealthEvidence? evidence = null) => new(nutrients.Calories, nutrients.SatFat,
        nutrients.Sodium, nutrients.Sugar, nutrients.Calcium, nutrients.Fiber, nutrients.Fat, nutrients.Protein)
    {
        Carbohydrates = nutrients.Carbs,
        Cholesterol = nutrients.Cholesterol,
        AddedSugars = nutrients.AddedSugars,
        Oxalate = nutrients.Oxalate,
        Potassium = nutrients.Potassium,
        Phosphorus = nutrients.Phosphorus,
        Sources = nutrients.Sources,
        Evidence = evidence
    };

    public static string OxalateSummary(IReadOnlyList<DiaryEntry> entries)
    {
        if (entries.Count == 0) return "";
        var estimates = entries.Select(entry => entry.Nutrition.Oxalate)
            .Where(value => value is double estimate && double.IsFinite(estimate) && estimate >= 0).ToArray();
        if (estimates.Length == 0) return $"Oxalate estimates available for 0 of {entries.Count} entries.";
        return $"Estimated oxalate subtotal: {estimates.Sum():0.##} mg from {estimates.Length} of {entries.Count} entries.";
    }

    public static HealthProfile Load(Store store) => JsonSerializer.Deserialize<HealthProfile>(store.LoadHealthProfileJson()) ?? new();

    public static void Save(Store store, HealthProfile profile) => store.SaveHealthProfileJson(JsonSerializer.Serialize(profile));
}
