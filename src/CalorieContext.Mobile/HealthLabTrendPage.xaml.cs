using System.Globalization;

namespace CalorieContext.Mobile;

public partial class HealthLabTrendPage : ContentPage
{
    private readonly LabSeries[] series;
    private readonly DatedValueChart chart = new();
    private readonly IReadOnlyList<MedicationChange> medicationChanges;
    private MedicationChangeDay[] visibleChanges = [];
    private DateOnly[] dates = [];
    private bool changingSeries;
    private bool showingChanges;

    internal HealthLabTrendPage(IReadOnlyList<HealthLabResult> results, HealthLabResult selected,
        IReadOnlyList<MedicationChange> medicationChanges)
    {
        series = LabSeries.Group(results);
        this.medicationChanges = medicationChanges;
        InitializeComponent();
        Plot.Drawable = chart;
        TestAndUnit.ItemsSource = series.Select(item => item.Label).ToArray();
        TestAndUnit.SelectedIndex = Array.FindIndex(series, item => item.Key == LabSeriesKey.For(selected));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Application.Current is { } app)
            app.RequestedThemeChanged += ThemeChanged;
    }

    protected override void OnDisappearing()
    {
        if (Application.Current is { } app)
            app.RequestedThemeChanged -= ThemeChanged;
        base.OnDisappearing();
    }

    private void ThemeChanged(object? sender, AppThemeChangedEventArgs e) => Plot.Invalidate();

    private void SeriesChanged(object? sender, EventArgs e)
    {
        if (TestAndUnit.SelectedIndex < 0)
            return;
        changingSeries = true;
        var selected = series[TestAndUnit.SelectedIndex];
        dates = selected.Results.Select(result => result.Day).Distinct().Order().ToArray();
        var choices = dates.Select(date => date.ToString("d", CultureInfo.CurrentCulture)).ToArray();
        FromDate.ItemsSource = new[] { "Earliest" }.Concat(choices).ToArray();
        ThroughDate.ItemsSource = new[] { "Latest" }.Concat(choices).ToArray();
        FromDate.SelectedIndex = ThroughDate.SelectedIndex = 0;
        changingSeries = false;
        ShowHistory(selected);
    }

    private void DateChanged(object? sender, EventArgs e)
    {
        if (!changingSeries && TestAndUnit.SelectedIndex >= 0)
            ShowHistory(series[TestAndUnit.SelectedIndex]);
    }

    private void ShowHistory(LabSeries selected)
    {
        var from = FromDate.SelectedIndex > 0 ? dates[FromDate.SelectedIndex - 1] : dates[0];
        var through = ThroughDate.SelectedIndex > 0 ? dates[ThroughDate.SelectedIndex - 1] : dates[^1];
        var history = selected.InRange(from, through, CultureInfo.CurrentCulture);
        PlotTitle.Text = selected.Test;
        History.ItemsSource = history.Results;
        HistoryHeading.IsVisible = history.Results.Count > 0;
        Plot.IsVisible = history.Readings.Count > 0;
        visibleChanges = MedicationChangeDay.InRange(medicationChanges, from, through);
        MedicationDates.IsVisible = visibleChanges.Length > 0;
        MedicationDates.Text = $"Medication changes · {visibleChanges.Sum(day => day.Changes.Length)}";
        MarkerHint.IsVisible = Plot.IsVisible && MedicationDates.IsVisible;
        if (from > through)
            PlotNote.Text = "Choose a through date on or after the from date.";
        else if (selected.Key.Unit.Length == 0)
            PlotNote.Text = "A reported unit is needed to chart these results.";
        else if (history.Readings.Count == 0)
            PlotNote.Text = "No numeric readings with this unit in the selected dates.";
        else
        {
            PlotNote.Text = $"{history.Readings.Count} of {history.Results.Count} plotted · {selected.Key.Unit}";
            chart.Show(from, through, history.Readings, visibleChanges.Select(day => day.Day).ToArray());
            SemanticProperties.SetDescription(Plot, $"{selected.Label}. {PlotNote.Text}. {from:d} through {through:d}.");
            Plot.Invalidate();
        }
    }

    private async void MarkerTapped(object? sender, TappedEventArgs e)
    {
        if (e.GetPosition(Plot) is Point position && chart.FindMarker(position) is DateOnly day)
            await ShowMedicationChangesAsync(day);
    }

    private async void MedicationDatesClicked(object? sender, EventArgs e) => await ShowMedicationChangesAsync(null);

    private async Task ShowMedicationChangesAsync(DateOnly? day)
    {
        if (showingChanges || visibleChanges.Length == 0)
            return;
        var days = visibleChanges;
        showingChanges = true;
        try
        {
            MedicationChangeDay? selected;
            if (day is DateOnly markerDay)
                selected = Array.Find(days, item => item.Day == markerDay);
            else if (days.Length == 1)
                selected = days[0];
            else
            {
                var choices = days.Select(item => item.Day.ToString("D", CultureInfo.CurrentCulture)).ToArray();
                string? date = await DisplayActionSheetAsync("Medication change dates", "Close", null, choices);
                int index = Array.IndexOf(choices, date);
                selected = index < 0 ? null : days[index];
            }
            if (selected is null)
                return;

            var details = selected.Changes.Select(change =>
            {
                string heading = $"{change.Name} · {MedicationChange.KindLabel(change.Kind)}";
                return change.HasNotes ? $"{heading}\n{change.Notes}" : heading;
            });
            await DisplayAlertAsync($"Medication changes · {selected.Day:d}", string.Join("\n\n", details), "Close");
        }
        finally
        {
            showingChanges = false;
        }
    }
}
