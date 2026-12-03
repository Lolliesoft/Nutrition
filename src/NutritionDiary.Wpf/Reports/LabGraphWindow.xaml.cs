using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed partial class LabGraphWindow : Window
{
    private sealed record Test(string Label, LabSeriesKey Key, LabResult[] Results);
    private readonly IReadOnlyList<MedicationChange> medication;
    private readonly ReportRange range;

    internal LabGraphWindow(Window owner, IReadOnlyList<LabResult> results, IReadOnlyList<MedicationChange> medication,
        ReportRange range, LabSeriesKey? selected)
    {
        this.medication = medication;
        this.range = range;
        InitializeComponent();
        Owner = owner;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        var tests = results.GroupBy(LabSeriesKey.For).Select(group => new Test(LabSeriesKey.LabelFor(group.First()), group.Key, group.ToArray()))
            .OrderBy(test => test.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        GraphTest.ItemsSource = tests;
        GraphTest.SelectedItem = tests.FirstOrDefault(test => test.Key == selected) ??
            tests.FirstOrDefault(test => test.Key.Unit.Length > 0) ?? tests.FirstOrDefault();
        SizeChanged += (_, _) =>
        {
            if (GraphPlot.Content is ReportChart chart) chart.Height = ChartHeight;
        };
        Loaded += (_, _) => GraphTest.Focus();
    }

    private double ChartHeight => Math.Clamp(ActualHeight - 350, 110, 230);

    private void GraphTest_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GraphTest.SelectedItem is not Test test) return;
        GraphResults.ItemsSource = test.Results;
        var trend = LabTrends.Build(test.Results, range.Start, range.End, medication);
        GraphPanel.Visibility = trend.Chart is null ? Visibility.Collapsed : Visibility.Visible;
        LabTrendDisplay.Show(GraphPlot, GraphLegend, trend, test.Results[0].Test, ChartHeight);
        GraphStatus.Text = test.Key.Unit.Length == 0 ? "These results have no recorded unit."
            : trend.Chart is null ? "This selection has no plain numeric results to chart."
            : LabTrendDisplay.Summary(trend, test.Results.Length);
    }
}
