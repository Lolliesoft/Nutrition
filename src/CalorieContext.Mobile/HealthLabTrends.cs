using System.Globalization;

namespace CalorieContext.Mobile;

internal readonly record struct LabSeriesKey(string Test, string Unit)
{
    internal static LabSeriesKey For(HealthLabResult result) => new(result.Test.Trim().ToUpperInvariant(), result.Unit.Trim());
}

internal sealed record LabSeries(LabSeriesKey Key, string Test, IReadOnlyList<HealthLabResult> Results)
{
    internal string Label => $"{Test} · {(Key.Unit.Length == 0 ? "No unit recorded" : Key.Unit)}";

    internal static LabSeries[] Group(IEnumerable<HealthLabResult> results) => results.GroupBy(LabSeriesKey.For)
        .Select(group =>
        {
            var entries = group.OrderByDescending(result => result.Day).ThenByDescending(result => result.Id).ToArray();
            return new LabSeries(group.Key, entries[0].Test, entries);
        })
        .OrderBy(series => series.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal LabHistory InRange(DateOnly from, DateOnly through, CultureInfo culture)
    {
        var history = Results.Where(result => result.Day >= from && result.Day <= through).ToArray();
        var readings = new List<DatedReading>();
        if (Key.Unit.Length > 0)
        {
            var numberFormat = (NumberFormatInfo)culture.NumberFormat.Clone();
            foreach (var result in history)
            {
                numberFormat.NumberDecimalSeparator = result.DecimalSeparator.Length > 0
                    ? result.DecimalSeparator : culture.NumberFormat.NumberDecimalSeparator;
                if (double.TryParse(result.Result.Replace('−', '-'), NumberStyles.Float, numberFormat, out double amount)
                    && double.IsFinite(amount))
                    readings.Add(new DatedReading(result.Day, amount));
            }
        }
        return new LabHistory(history, readings);
    }
}

internal sealed record LabHistory(IReadOnlyList<HealthLabResult> Results, IReadOnlyList<DatedReading> Readings);

internal sealed record MedicationChangeDay(DateOnly Day, MedicationChange[] Changes)
{
    internal static MedicationChangeDay[] InRange(IEnumerable<MedicationChange> changes, DateOnly from, DateOnly through) =>
        changes.Where(change => change.Day >= from && change.Day <= through)
            .GroupBy(change => change.Day).OrderBy(group => group.Key)
            .Select(group => new MedicationChangeDay(group.Key, group.ToArray())).ToArray();
}
