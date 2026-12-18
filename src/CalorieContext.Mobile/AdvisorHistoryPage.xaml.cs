using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class AdvisorHistoryPage : ContentPage
{
    private readonly DiaryStore store;
    private readonly DateOnly end;
    private AdvisorDay[] days = [];
    private int version;

    internal AdvisorHistoryPage(DiaryStore diary, DateOnly end)
    {
        (store, this.end) = (diary, end);
        InitializeComponent();
        LengthPicker.ItemsSource = HistoryComparison.Lengths.Select(n => $"{n} days").ToArray();
        LengthPicker.SelectedIndex = 0;
    }

    private async void Changed(object? sender, EventArgs args)
    {
        if (LengthPicker.SelectedIndex < 0) return;
        var length = HistoryComparison.Lengths[LengthPicker.SelectedIndex];
        int request = ++version;
        Range.Text = $"{NutrientTrendReport.FirstDay(end, length):MMM d} – {end:MMM d, yyyy}";
        Status.Text = "Reading diary…";
        Highlights.IsVisible = false;
        days = [];
        Rows.ItemsSource = null;
        try
        {
            var result = await Task.Run(() => store.ReadAdvisorHistory(end, length));
            if (request != version) return;
            days = result.Days;
            int alerts = days.Count(d => d.Review.Alerts.Count != 0);
            Status.Text = days.Length == 0 ? "No logged meals in this period."
                : days.All(d => d.Review.Report.Length == 0) ? "No active checks for these foods"
                : alerts == 0 ? $"No alerts across {DiaryStreak.Format(days.Length)} of logging"
                : $"Alerts on {alerts} of {DiaryStreak.Format(days.Length)}";
            Patterns.Text = string.Join("\n\n", result.Highlights);
            Highlights.IsVisible = days.Length > 0 && result.Highlights.Length != 0;
            FilterChanged(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { if (request == version) Status.Text = "Couldn’t read your diary. Please try again."; }
    }

    private void FilterChanged(object? sender, EventArgs e) =>
        Rows.ItemsSource = AlertsOnly.IsToggled ? days.Where(d => d.Review.Alerts.Count != 0).ToArray() : days;

    private async void DetailsClicked(object? sender, EventArgs args)
    {
        if (sender is Button { CommandParameter: AdvisorDay day })
            await DisplayAlertAsync(day.Date, day.Review.Report.Length > 0 ? day.Review.Report : day.Preview, "Close");
    }
}
