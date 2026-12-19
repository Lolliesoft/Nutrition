using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal readonly record struct NutrientCheckSettings(bool Enabled, double? Target);

internal readonly record struct KidneyCarePlan(bool Enabled, double? PotassiumMaximum, double? PhosphorusMaximum,
    double? ProteinMaximum)
{
    internal (AdvisorNutrient Nutrient, double? Maximum)[] Nutrients => Enabled
        ? [(AdvisorNutrient.Potassium, PotassiumMaximum), (AdvisorNutrient.Phosphorus, PhosphorusMaximum),
            (AdvisorNutrient.Protein, ProteinMaximum)]
        : [];
}

internal readonly record struct LabelCheckSettings(FoodAllergens Allergens, bool Gluten)
{
    internal const FoodAllergens AvailableAllergens = FoodAllergens.Milk | FoodAllergens.Egg | FoodAllergens.Fish
        | FoodAllergens.Crustaceans | FoodAllergens.TreeNuts | FoodAllergens.Peanut | FoodAllergens.Wheat
        | FoodAllergens.Soy | FoodAllergens.Sesame;

    internal bool Enabled => Allergens != FoodAllergens.None || Gluten;
}

internal readonly record struct HealthAdvisorSettings(NutrientCheckSettings Sodium, NutrientCheckSettings SaturatedFat,
    NutrientCheckSettings MealCarbs = default, KidneyCarePlan Kidney = default, LabelCheckSettings Labels = default,
    AdvisorCareSettings Care = default);

internal sealed record AdvisorNutrient(string Name, string Unit, string AutomationName, Func<Nutrition, double?> Read)
{
    internal string DisplayName => char.ToUpperInvariant(Name[0]) + Name[1..];
    internal static readonly AdvisorNutrient Sodium = new("sodium", "mg", nameof(Sodium), nutrition => nutrition.Details.Sodium);
    internal static readonly AdvisorNutrient SaturatedFat = new("saturated fat", "g", nameof(SaturatedFat), nutrition => nutrition.Details.SaturatedFat);
    internal static readonly AdvisorNutrient MealCarbs = new("carbs", "g", nameof(MealCarbs), nutrition => nutrition.Carbs);
    internal static readonly AdvisorNutrient Potassium = new("potassium", "mg", nameof(Potassium), nutrition => nutrition.Details.Potassium);
    internal static readonly AdvisorNutrient Phosphorus = new("phosphorus", "mg", nameof(Phosphorus), nutrition => nutrition.Details.Phosphorus);
    internal static readonly AdvisorNutrient Protein = new("protein", "g", nameof(Protein), nutrition => nutrition.Protein);
}

internal readonly record struct LoggedNutrient(double KnownTotal, int KnownEntries, int EntryCount)
{
    internal bool IsComplete => KnownEntries == EntryCount;
    internal double? Subtotal => IsComplete || KnownEntries > 0 ? EnergyBalance.Known(KnownTotal) : null;

    internal LoggedNutrient Include(double? value) => EnergyBalance.Known(value) is double amount && amount >= 0
        ? new(KnownTotal + amount, KnownEntries + 1, EntryCount + 1)
        : new(KnownTotal, KnownEntries, EntryCount + 1);

    internal static LoggedNutrient ForDay(IEnumerable<DiaryEntry> entries, AdvisorNutrient nutrient, long? replacingId = null) =>
        ForDay(entries, nutrient.Read, replacingId);

    internal static LoggedNutrient ForMealCarbs(IEnumerable<DiaryEntry> entries, string meal, long? replacingId = null) =>
        ForDay(entries.Where(entry => entry.Meal == meal), AdvisorNutrient.MealCarbs, replacingId);

    internal static LoggedNutrient ForDay(IEnumerable<DiaryEntry> entries, Func<Nutrition, double?> read, long? replacingId = null)
    {
        LoggedNutrient logged = default;
        foreach (var entry in entries)
        {
            if (entry.Id == replacingId)
                continue;

            logged = logged.Include(read(entry.Nutrition));
        }
        return logged;
    }
}

internal readonly record struct NutrientCheck(LoggedNutrient Logged, double? Portion, double? Target)
{
    internal double? KnownPortion => EnergyBalance.Known(Portion) is double amount && amount >= 0 ? amount : null;
    internal double? Projected => EnergyBalance.Known(Logged.KnownTotal + KnownPortion);
    internal PortionBudget? Comparison => Logged.IsComplete
        ? HealthAdvisor.ComparePortionToTarget(Logged.KnownTotal, KnownPortion, Target)
        : null;
}
