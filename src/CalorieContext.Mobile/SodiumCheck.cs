using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal readonly record struct HealthAdvisorSettings(bool Enabled, double? SodiumTarget);

internal readonly record struct LoggedSodium(double KnownTotal, int KnownEntries, int EntryCount)
{
    internal bool IsComplete => KnownEntries == EntryCount;
    internal double? Subtotal => IsComplete || KnownEntries > 0 ? EnergyBalance.Known(KnownTotal) : null;

    internal static LoggedSodium ForDay(IEnumerable<DiaryEntry> entries, long? replacingId = null)
    {
        double total = 0;
        int known = 0;
        int count = 0;
        foreach (var entry in entries)
        {
            if (entry.Id == replacingId)
                continue;

            count++;
            if (EnergyBalance.Known(entry.Nutrition.Details.Sodium) is double amount && amount >= 0)
            {
                total += amount;
                known++;
            }
        }
        return new(total, known, count);
    }
}

internal readonly record struct SodiumCheck(LoggedSodium Logged, double? Portion, double? Target)
{
    internal double? KnownPortion => EnergyBalance.Known(Portion) is double amount && amount >= 0 ? amount : null;
    internal double? Projected => EnergyBalance.Known(Logged.KnownTotal + KnownPortion);
    internal PortionBudget? Comparison => Logged.IsComplete
        ? HealthAdvisor.ComparePortionToTarget(Logged.KnownTotal, KnownPortion, Target)
        : null;
}
