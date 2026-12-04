using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed partial class HealthDashboardWindow : Window
{
    private static readonly int[] Periods = [7, 14, 30, 90];
    private readonly DateOnly end;
    private readonly Store store;
    private readonly IReadOnlyDictionary<DateOnly, HealthDiaryDay> diary;
    private readonly double? waterGoal, fiberGoal;
    private readonly Func<Window, HealthProfile> editProfile;
    private HealthProfile? displayedProfile;

    public DateOnly? OpenDiaryDate { get; private set; }

    public HealthDashboardWindow(Window owner, Store store, DateOnly end, HealthProfile profile, Func<Window, HealthProfile> editProfile)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        this.end = end;
        this.store = store;
        this.editProfile = editProfile;
        diary = store.ReadHealthDiary(ReportRange.EndingOn(end, Periods[^1]));
        waterGoal = store.Goal("water_target");
        fiberGoal = store.Goal("fiber_target");
        SelectedDay.Text = $"Diary date · {end:ddd, MMM d, yyyy}";
        PeriodBox.ItemsSource = Periods;
        PeriodBox.SelectedIndex = 0;
        ApplyProfile(profile);
        SizeChanged += (_, _) =>
        {
            if (TrendChart.Content is ReportChart chart) chart.Height = ChartHeight;
        };
    }

    private void ApplyProfile(HealthProfile profile)
    {
        if (profile == displayedProfile) return;
        displayedProfile = profile;
        var previous = (ConditionBox.SelectedItem as HealthDashboardCondition)?.Label;
        var lastMetric = (MetricBox.SelectedItem as MetricTile)?.Metric.Label;
        var conditions = HealthDashboard.Conditions(profile, waterGoal, fiberGoal);
        bool enabled = conditions.Length > 0;
        ConditionBox.ItemsSource = conditions;
        ConditionBox.SelectedItem = conditions.FirstOrDefault(condition => condition.Label == previous) ?? conditions.FirstOrDefault();
        if (ConditionBox.SelectedItem is HealthDashboardCondition selected && selected.Label == previous &&
            MetricBox.Items.OfType<MetricTile>().FirstOrDefault(item => item.Metric.Label == lastMetric) is MetricTile tile)
            MetricBox.SelectedItem = tile;
        EmptyProfile.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        DashboardLayout.Visibility = OpenDayButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Condition_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ConditionBox.SelectedItem is not HealthDashboardCondition condition) return;
        ConditionTitle.Text = condition.Label;
        diary.TryGetValue(end, out var day);
        MetricBox.ItemsSource = condition.Metrics.Select(metric =>
        {
            var value = metric.Measure(day);
            var status = metric.Status(value);
            string label = StatusText(status);
            if (status == HealthDayStatus.Partial) label += $" · {value.Covered:N0} of {value.Entries:N0}";
            return new MetricTile(metric, FormatAmount(metric, value.Amount), label, StatusBrush(status));
        }).ToArray();
        MetricBox.SelectedIndex = 0;
    }

    private void Trend_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PeriodBox.SelectedItem is not int length || MetricBox.SelectedItem is not MetricTile tile) return;
        var metric = tile.Metric;
        var range = ReportRange.EndingOn(end, length);
        var days = Enumerable.Range(0, range.Days).Select(i => metric.Measure(diary.GetValueOrDefault(range.DateAt(i)))).ToArray();
        var rows = days.Select((day, i) =>
        {
            var status = metric.Status(day);
            string coverage = metric.Coverage is string coverageType && day.Entries > 0
                ? $"{day.Covered:N0} of {day.Entries:N0} {coverageType}" : "—";
            return new DailyRow(range.DateAt(i), FormatAmount(metric, day.Amount), coverage, StatusText(status), StatusBrush(status));
        }).ToArray();

        TrendTitle.Text = metric.Label;
        RangeSummary.Text = $"{range.Label}  ·  {days.Count(day => day.Complete):N0} of {range.Days:N0} days with complete data";
        GoalSummary.Text = metric.Goal is double goal
            ? $"Personal {(metric.Minimum ? "minimum" : "budget")} · {FormatAmount(metric, goal)} per day" : "";
        MetricNote.Text = metric.Note ?? "";
        MetricNote.Visibility = metric.Note is null ? Visibility.Collapsed : Visibility.Visible;
        CoverageColumn.Visibility = metric.Coverage is null ? Visibility.Collapsed : Visibility.Visible;
        DailyValues.ItemsSource = rows.Reverse().ToArray();

        var trend = HealthDashboard.Trend(metric, range, days);
        Legend.Children.Clear();
        foreach (var series in trend.Series) Legend.Children.Add(ReportLayout.Swatch(series.Label, series.BrushKey, series.Style));
        const string instructions = "Point at the chart or use the arrow keys to read daily values.";
        ChartReadout.Text = instructions;
        var chart = new ReportChart(trend, interactive: true) { Height = ChartHeight };
        chart.CursorChanged += offset =>
        {
            if (offset is int day)
            {
                var row = rows[day];
                ChartReadout.Text = $"{row.DateLabel}  ·  {row.Amount}  ·  {row.Status}";
                if (row.Coverage != "—") ChartReadout.Text += $"  ·  {row.Coverage}";
            }
            else ChartReadout.Text = instructions;
        };
        TrendChart.Content = chart;
    }

    private double ChartHeight => Math.Clamp(ActualHeight - 450, 120, 192);

    private void HealthProfile_Click(object sender, RoutedEventArgs e) => ApplyProfile(editProfile(this));

    private void HealthRecords_Click(object sender, RoutedEventArgs e) => new HealthRecordsWindow(this, store, end).ShowDialog();

    private void HealthSchedule_Click(object sender, RoutedEventArgs e) =>
        new HealthScheduleWindow(this, store, DateOnly.FromDateTime(DateTime.Today), HealthScheduleView.Upcoming).ShowDialog();

    private void History_Click(object sender, RoutedEventArgs e)
    {
        var history = new HealthHistoryWindow(this, store, end, diary, PeriodBox.SelectedItem is int days ? days : Periods[0]);
        if (history.ShowDialog() != true) return;
        OpenDiaryDate = history.OpenDiaryDate;
        DialogResult = true;
    }

    private void Day_Changed(object sender, SelectionChangedEventArgs e) => OpenDayButton.IsEnabled = DailyValues.SelectedItem is DailyRow;

    private void OpenDay_Click(object sender, RoutedEventArgs e)
    {
        if (DailyValues.SelectedItem is not DailyRow row) return;
        OpenDiaryDate = row.Date;
        DialogResult = true;
    }

    private static string FormatAmount(HealthMetric metric, double? amount)
    {
        var unit = (metric.Unit, amount) switch { ("entries", 1) => "entry", ("cups", 1) => "cup", _ => metric.Unit };
        return ReportViews.Format(amount, unit);
    }

    private static string StatusText(HealthDayStatus status) => status switch
    {
        HealthDayStatus.Unlogged => "No log",
        HealthDayStatus.Unknown => "No values available",
        HealthDayStatus.Partial => "Partial data",
        HealthDayStatus.WithinBudget => "Within budget",
        HealthDayStatus.OverBudget => "Over budget",
        HealthDayStatus.MetMinimum => "Minimum met",
        HealthDayStatus.BelowMinimum => "Below minimum",
        _ => "Recorded"
    };

    private Brush StatusBrush(HealthDayStatus status) => (Brush)FindResource(status switch
    {
        HealthDayStatus.OverBudget => "DangerText",
        HealthDayStatus.Partial or HealthDayStatus.BelowMinimum => "WarningText",
        HealthDayStatus.WithinBudget or HealthDayStatus.MetMinimum => "PositiveText",
        _ => "MutedText"
    });

    private sealed record MetricTile(HealthMetric Metric, string Amount, string Status, Brush StatusBrush)
    {
        public string AccessibleName => $"{Metric.Label}, {Amount}, {Status}";
    }

    private sealed record DailyRow(DateOnly Date, string Amount, string Coverage, string Status, Brush StatusBrush)
    {
        public string DateLabel => $"{Date:ddd, MMM d, yyyy}";
    }
}
