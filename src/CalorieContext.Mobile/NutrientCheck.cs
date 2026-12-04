using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal readonly record struct NutrientCheckSettings(bool Enabled, double? Target);

internal readonly record struct HealthAdvisorSettings(NutrientCheckSettings Sodium, NutrientCheckSettings SaturatedFat);

internal sealed record AdvisorNutrient(string Name, string Unit, string AutomationName, Func<NutritionDetails, double?> Read)
{
    internal static readonly AdvisorNutrient Sodium = new("sodium", "mg", nameof(Sodium), details => details.Sodium);
    internal static readonly AdvisorNutrient SaturatedFat = new("saturated fat", "g", nameof(SaturatedFat), details => details.SaturatedFat);
}

internal readonly record struct LoggedNutrient(double KnownTotal, int KnownEntries, int EntryCount)
{
    internal bool IsComplete => KnownEntries == EntryCount;
    internal double? Subtotal => IsComplete || KnownEntries > 0 ? EnergyBalance.Known(KnownTotal) : null;

    internal static LoggedNutrient ForDay(IEnumerable<DiaryEntry> entries, AdvisorNutrient nutrient, long? replacingId = null) =>
        ForDay(entries, nutrition => nutrient.Read(nutrition.Details), replacingId);

    internal static LoggedNutrient ForDay(IEnumerable<DiaryEntry> entries, Func<Nutrition, double?> read, long? replacingId = null)
    {
        double total = 0;
        int known = 0;
        int count = 0;
        foreach (var entry in entries)
        {
            if (entry.Id == replacingId)
                continue;

            count++;
            if (EnergyBalance.Known(read(entry.Nutrition)) is double amount && amount >= 0)
            {
                total += amount;
                known++;
            }
        }
        return new(total, known, count);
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
