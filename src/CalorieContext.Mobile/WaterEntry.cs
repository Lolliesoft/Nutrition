using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record WaterEntry(long Id, DateOnly Day, int Millilitres, int MinuteAdded)
{
    internal const int MaxMillilitres = 9999;

    internal static bool IsValidAmount(int amount) => amount is > 0 and <= MaxMillilitres;

    internal static string Format(long millilitres) => $"{millilitres:N0} mL";

    public string Amount => Format(Millilitres);
    public string TimeAdded => TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(MinuteAdded)).ToString("t", CultureInfo.CurrentCulture);
    public string EditDescription => $"Edit {Amount}, added at {TimeAdded}";
    public string RemoveDescription => $"Remove {Amount}, added at {TimeAdded}";
}

internal sealed record WaterDay(IReadOnlyList<WaterEntry> Entries, int? Goal)
{
    internal long Millilitres => Entries.Sum(static entry => (long)entry.Millilitres);
}

internal readonly record struct WaterDayTotal(DateOnly Day, long Millilitres);
