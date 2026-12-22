using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WorkoutInsightsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly end;
    private readonly HistoryPlot chart;
    private int span = 7;
    private WorkoutHistory? history;

    internal WorkoutInsightsPage(DiaryStore diary, DateOnly anchor, WorkoutMeasure initial = WorkoutMeasure.Minutes)
    {
        InitializeComponent();
        this.diary = diary;
        end = anchor;
        chart = new(Plot, PreviousPoint, NextPoint, connect: true, bridgeGaps: false);
        MetricPicker.ItemsSource = Enum.GetValues<WorkoutMeasure>()
            .Select(m => m == WorkoutMeasure.ActiveCalories ? "Active kcal" : m.ToString()).ToArray();
        MetricPicker.SelectedIndex = (int)initial;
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
            SemanticProperties.SetDescription(button, span == length ? $"{button.Text}, selected" : button.Text);
        }
        if (history == null || Category.SelectedIndex < 0 || MetricPicker.SelectedIndex < 0) return;
        var metric = (WorkoutMeasure)MetricPicker.SelectedIndex;
        var type = Category.SelectedIndex == 0 ? null : Category.SelectedItem as string;
        var result = WorkoutInsights.Create(history, end, span, metric, type, DailyNavigation.Today);
        Dates.Text = $"{result.First:MMM d, yyyy} – {end:MMM d, yyyy}";
        if (history.Entries.Length == 0) return;
        Report.IsVisible = true;
        Total.Text = result.Total;
        Sources.Text = result.Energy?.Sources;
        Sources.IsVisible = result.Energy?.Known > 0;
        EnergyNote.IsVisible = result.Energy?.Sessions > 0;
        Coverage.Text = result.Coverage;
        Coverage.IsVisible = result.Coverage.Length > 0;
        Compare.Text = result.Comparison;
        Longest.Text = result.BestDuration;
        Farthest.Text = result.BestDistance;
        Farthest.IsVisible = !string.IsNullOrEmpty(result.BestDistance);
        RecordNote.Text = $"{type ?? "All activities"} saved through {end:MMM d, yyyy}";
        Points.IsVisible = result.Readings.Length > 0;
        if (!Points.IsVisible)
        {
            chart.Clear();
            return;
        }
        chart.Show(result.First, end, result.Readings, index =>
        {
            var reading = result.Readings[index];
            string value = metric switch
            {
                WorkoutMeasure.Minutes => ActivityCheckIn.FormatMinutes(reading.Value),
                WorkoutMeasure.Distance => $"{reading.Value:0.##} km",
                WorkoutMeasure.ActiveCalories => $"{WorkoutEnergy.Amount(reading.Value)} kcal",
                _ => reading.Value == 1 ? "1 session" : $"{reading.Value:0} sessions"
            };
            FocusValue.Text = $"{reading.Day:ddd, MMM d} · {value}" + (result.PartialDays.Contains(reading.Day) ? " (partial)" : "");
        });
    }
}
