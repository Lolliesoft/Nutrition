using System.Globalization;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record WaterEntry(long Id, DateOnly Day, long Millilitres, int? MinuteAdded)
{
    internal const int MaxMillilitres = 9999;

    internal static bool IsValidAmount(long amount) => amount is > 0 and <= MaxMillilitres;
    internal bool IsDailyTotal => MinuteAdded is null;

    internal static string Format(long millilitres) => $"{millilitres:N0} mL";

    internal WaterUnit Unit { get; init; }
    public string Amount => Unit.Format(Millilitres);
    public string TimeAdded => MinuteAdded is int minute
        ? TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)).ToString("t", CultureInfo.CurrentCulture)
        : "Daily total from Windows";
    public string EditDescription => $"Edit {Amount}, {TimeAdded}";
    public string RemoveDescription => $"Remove {Amount}, {TimeAdded}";
}

internal sealed record WaterDay(IReadOnlyList<WaterEntry> Entries, int? Goal, WaterUnit Unit = default)
{
    // Even an empty log belongs to the specific date the user reviewed.
    internal DateOnly? Day { get; init; }
    internal long Millilitres => Entries.Sum(static entry => entry.Millilitres);
    internal double? GoalRatio => Goal is > 0 ? (double)Millilitres / Goal.Value : null;
    internal string Percentage => PercentageFor(Millilitres);

    internal string PercentageFor(long totalMl)
    {
        if (Goal is not > 0 || totalMl < 0) return "";
        decimal percent = totalMl * 100m / Goal.Value;
        return percent is > 0 and < 1 ? "<1%" : $"{decimal.Truncate(percent):N0}%";
    }

    internal int QuickStep(bool add, int? configuredMl = null)
    {
        int step = configuredMl is int ml && WaterEntry.IsValidAmount(ml) ? ml : Unit.QuickAmount();
        return add ? step : (int)Math.Min(step, Millilitres);
    }

    internal bool CanAdjust(bool add, int amountMl) => WaterEntry.IsValidAmount(amountMl) &&
        WaterDiaryTransfer.IsValidTotal(Millilitres + (add ? amountMl : -amountMl));

    internal bool Matches(WaterDay other) => Day == other.Day && Goal == other.Goal &&
        Unit == other.Unit && Entries.SequenceEqual(other.Entries);
}

internal sealed record DashboardWaterChange(DateOnly Day, WaterDay Before, WaterDay After)
{
    internal long Delta => After.Millilitres - Before.Millilitres;
    internal string Message => (Delta > 0 ? "Added " : "Removed ") + Before.Unit.Format(Math.Abs(Delta)) + " of water";
}

internal readonly record struct WaterDayTotal(DateOnly Day, long Millilitres);
