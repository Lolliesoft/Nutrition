using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WorkoutInsightsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly end;
    private readonly HistoryPlot chart;
    private int span = 7;
    private WorkoutHistory? history;

    internal WorkoutInsightsPage(DiaryStore diary, DateOnly anchor)
    {
        InitializeComponent();
        this.diary = diary;
        end = anchor > DailyNavigation.Today ? DailyNavigation.Today : anchor;
        chart = new(Plot, PreviousPoint, NextPoint, true);
        MetricPicker.ItemsSource = Enum.GetNames<WorkoutMeasure>();
        MetricPicker.SelectedIndex = 0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (history != null) return;
        try
        {
            history = await Task.Run(() => diary.ReadWorkoutHistory(DateOnly.MinValue, end));
            Category.ItemsSource = new[] { "All activities" }.Concat(history.Entries.Select(e => e.Category).Distinct().Order()).ToList();
            Category.SelectedIndex = 0;
            Status.IsVisible = history.Entries.Length == 0;
            Status.Text = "Save a workout or log an activity in Check-ins to see your trends.";
            Refresh();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.Text = "Couldn’t read saved activities. Try again.";
        }
    }

    private void PeriodClicked(object? sender, EventArgs e)
    {
        span = sender == Week ? 7 : sender == Month ? 28 : 90;
        Refresh();
    }

    private void FilterChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        foreach (var (button, length) in new[] { (Week, 7), (Month, 28), (Quarter, 90) })
        {
            button.SetDynamicResource(BackgroundColorProperty, span == length ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, span == length ? "AccentText" : "Accent");
        }
        if (history == null || Category.SelectedIndex < 0 || MetricPicker.SelectedIndex < 0) return;
        var metric = (WorkoutMeasure)MetricPicker.SelectedIndex;
        var type = Category.SelectedIndex == 0 ? null : Category.SelectedItem as string;
        var result = WorkoutInsights.Create(history, end, span, metric, type);
        Dates.Text = $"{result.First:MMM d, yyyy} – {end:MMM d, yyyy}";
        if (history.Entries.Length == 0) return;
        Report.IsVisible = true;
        Total.Text = result.Total;
        Coverage.Text = result.Coverage;
        Compare.Text = result.Comparison;
        Longest.Text = result.BestDuration;
        Farthest.Text = result.BestDistance;
        Farthest.IsVisible = !string.IsNullOrEmpty(result.BestDistance);
        RecordNote.Text = $"{type ?? "All activities"} saved through {end:MMM d, yyyy}";
        Plot.IsVisible = PreviousPoint.IsEnabled = NextPoint.IsEnabled = result.Readings.Length > 0;
        FocusValue.Text = "No values";
        chart.Show(result.First, end, result.Readings, index =>
        {
            var reading = result.Readings[index];
            string unit = metric switch { WorkoutMeasure.Minutes => "min", WorkoutMeasure.Distance => "km", _ => reading.Value == 1 ? "session" : "sessions" };
            FocusValue.Text = $"{reading.Day:ddd, MMM d} · {reading.Value:0.##} {unit}";
        });
    }
}
