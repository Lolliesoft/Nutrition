namespace NutritionDiary.Wpf;

internal readonly record struct LabSeriesKey(string Test, string Unit)
{
    internal static LabSeriesKey For(LabResult result) =>
        new(result.Test.Trim().ToUpperInvariant(), result.Unit.Trim());

    internal static string LabelFor(LabResult result) =>
        $"{result.Test} · {(result.Unit.Length == 0 ? "No unit recorded" : result.Unit)}";
}

internal sealed record LabTrend(ReportTrend? Chart, int Plotted, MedicationChange[] Markers);

internal static class LabTrends
{
    internal static LabTrend Build(IReadOnlyList<LabResult> results, DateOnly? from, DateOnly? to,
        IReadOnlyList<MedicationChange> medicationChanges)
    {
        if (results.Count == 0 || string.IsNullOrWhiteSpace(results[0].Unit)) return new(null, 0, []);
        var range = new ReportRange(from ?? results.Min(row => row.Date), to ?? results.Max(row => row.Date));
        var points = results.Select(row => (row.Date, Reading: LabReference.Evaluate(row)))
            .Where(point => point.Reading.Number.HasValue).ToArray();
        if (points.Length == 0) return new(null, 0, []);

        var series = new List<PlotSeries>();
        foreach (var group in points.GroupBy(point => PointStyle(point.Reading.Status)))
        {
            var layers = new List<Dictionary<int, double>>();
            foreach (var day in group.GroupBy(point => point.Date))
            {
                int offset = day.Key.DayNumber - range.Start.DayNumber;
                int index = 0;
                foreach (var point in day)
                {
                    if (index == layers.Count) layers.Add(new());
                    layers[index++].Add(offset, point.Reading.Number!.Value);
                }
            }
            var style = group.Key;
            series.AddRange(layers.Select(layer => new PlotSeries(style.Label, style.Brush, PlotStyle.Points, layer) { Marker = style.Marker }));
        }
        if (points[0].Reading.Bounds is LabBounds shared && points.All(point => point.Reading.Bounds == shared))
        {
            var levels = new[] { shared.Lower?.Value, shared.Upper?.Value }.OfType<double>().Distinct();
            series.AddRange(levels.Select(level => new PlotSeries("Lab reference limits", "MutedText", PlotStyle.Dashed,
                new Dictionary<int, double>(), Level: level)));
        }
        var markers = medicationChanges.Where(change => range.Contains(change.Date)).ToArray();
        var chart = new ReportTrend(range, null, results[0].Unit, series.ToArray(), TightAxis: true)
        {
            EventOffsets = markers.Select(change => change.Date.DayNumber - range.Start.DayNumber).Distinct().ToArray()
        };
        return new(chart, points.Length, markers);
    }

    private static (string Label, string Brush, PlotMarker Marker) PointStyle(LabRangeStatus status) => status switch
    {
        LabRangeStatus.InRange => ("In range", "PositiveText", PlotMarker.Circle),
        LabRangeStatus.BelowRange or LabRangeStatus.AboveRange => ("Outside range", "WarningText", PlotMarker.Diamond),
        LabRangeStatus.ReportedCritical => ("Lab-marked critical", "DangerText", PlotMarker.Square),
        _ => ("Not classified", "MutedText", PlotMarker.Hollow)
    };
}
