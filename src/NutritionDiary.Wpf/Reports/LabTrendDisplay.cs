using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal static class LabTrendDisplay
{
    internal static void Show(ContentControl plot, WrapPanel legend, LabTrend? trend, string test, double height)
    {
        plot.Content = null;
        legend.Children.Clear();
        if (trend?.Chart is not ReportTrend data) return;
        var chart = new ReportChart(data, interactive: false) { Height = height };
        AutomationProperties.SetName(chart, $"{test} results in {data.Unit} by date and lab reference status");
        AutomationProperties.SetHelpText(chart, "The lab results table gives exact readings and range status.");
        plot.Content = chart;
        foreach (var item in data.Series.DistinctBy(series => series.Label))
            legend.Children.Add(ReportLayout.Swatch(item.Label, item.BrushKey, item.Style, item.Marker));
        if (trend.Markers.Length > 0)
            legend.Children.Add(ReportLayout.Swatch("Medication change", "InfoText", PlotStyle.Dashed));
    }

    internal static string Summary(LabTrend trend, int total) =>
        $"{trend.Plotted:N0} of {total:N0} results plotted · {trend.Chart!.Range.Label}" +
        (trend.Markers.Length > 0 ? " · Dashed vertical lines mark medication changes" : "");
}
