using System.Globalization;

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
    internal long Millilitres => Entries.Sum(static entry => (long)entry.Millilitres);
    internal double? GoalRatio => Goal is > 0 ? (double)Millilitres / Goal.Value : null;
    internal string Percentage => GoalRatio is not double ratio ? "" : $"{(ratio is > 0 and < .01 ? "<1" : Math.Floor(ratio * 100 + 1e-9).ToString("N0"))}%";
}

internal sealed record DashboardWaterChange(DateOnly Day, WaterDay Before, WaterDay After)
{
    internal long Delta => After.Millilitres - Before.Millilitres;
    internal string Message => (Delta > 0 ? "Added " : "Removed ") + Before.Unit.Format(Math.Abs(Delta)) + " of water";
}

internal readonly record struct WaterDayTotal(DateOnly Day, long Millilitres);
