using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BiometricTrendPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Measurement type;
    private DateOnly end, selected;
    private int days = 7, generation;
    private BiometricComparison? report;
    private BiometricReading[] readings = [], daily = [];
    private DiaryComparisonDay[] totals = [];
    private bool updating, opening;

    internal BiometricTrendPage(DiaryStore diary, DateOnly day, BioMetric metric)
    {
        this.diary = diary;
        type = Measurement.For(metric);
        end = selected = day;
        InitializeComponent();
        Title = type.Name;
        if (metric == BioMetric.Weight) Add.Text = "Check-in";
        Compare.ItemsSource = DiaryMeasure.Options.Select(m => m.Name).ToArray();
        Compare.SelectedIndex = DiaryMeasure.DefaultIndex(metric);
        Trend.Chosen += SelectDay;
        Bars.Chosen += SelectDay;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        generation++;
        base.OnDisappearing();
    }

    private async Task LoadAsync()
    {
        int request = ++generation;
        DateOnly last = end;
        int span = days;
        report = null;
        Details.IsVisible = false;
        Status.Text = "Loading readings…";
        Status.IsVisible = true;
        var first = BiometricHistory.Start(last, span);
        Earlier.IsEnabled = first > DateOnly.MinValue;
        Later.IsEnabled = last < DateOnly.MaxValue;
        Dates.Text = $"{first.ToString(first.Year == last.Year ? "MMM d" : "MMM d, yyyy")} – {last:MMM d, yyyy} ▾";
        foreach (var (button, length) in new[] { (Week, 7), (Month, 30), (Quarter, 90) })
        {
            button.SetDynamicResource(Button.BackgroundColorProperty, length == span ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, length == span ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, button.Text + (length == span ? ", selected" : ""));
        }
        try
        {
            var loaded = await Task.Run(() => diary.ReadBiometricComparison(last, span));
            if (generation != request) return;
            updating = true;
            report = loaded;
            readings = report.History.For(type.Metric);
            var units = readings.Select(r => r.Unit).Distinct().ToArray();
            Unit.IsVisible = units.Length > 1;
            string? previous = Unit.SelectedItem as string;
            Unit.ItemsSource = units.Length > 0 ? units : type.Units;
            Unit.SelectedIndex = previous != null && units.Contains(previous) ? Array.IndexOf(units, previous) : 0;
            if (selected < first || selected > last) selected = last;
            updating = false;
            DrawReadings();
            DrawDiary();
            Status.IsVisible = false;
            Details.IsVisible = true;
            ShowDay();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            if (generation == request) Status.Text = "Couldn’t read this period. Tap the dates to try again.";
        }
    }

    private void DrawReadings()
    {
        if (report == null || Unit.SelectedItem is not string unit) return;
        var history = report.History;
        daily = history.Daily(type.Metric, unit);
        Trend.IsVisible = daily.Length > 0;
        Trend.Drawable = new BiometricPlot(history.First, history.Last, daily);
        Legend.Text = type.Metric == BioMetric.Pressure ? "━ Systolic   ┄ Diastolic   ·   Daily latest" : $"Daily latest · {unit}";
        Legend.IsVisible = daily.Length > 0;
        Change.Text = daily.Length switch
        {
            0 => "No readings in this period.",
            1 => $"One day recorded · {daily[0].Day:MMM d}",
            _ => $"{daily.Length} days recorded · {daily[0].Day:MMM d} to {daily[^1].Day:MMM d} · {Difference()} {unit}"
        };
        SemanticProperties.SetDescription(Trend, $"{type.Name}. {Legend.Text}. {Change.Text}");
        string Difference()
        {
            string Delta(double change) => change.ToString("+0.##;-0.##;0");
            string delta = Delta(daily[^1].Value - daily[0].Value);
            if (daily[^1].Diastolic is double lower) delta += "/" + Delta(lower - daily[0].Diastolic!.Value);
            return delta;
        }
    }

    private void DrawDiary()
    {
        if (report == null || Compare.SelectedIndex < 0) return;
        totals = report.Compare(DiaryMeasure.Options[Compare.SelectedIndex]);
        Bars.IsVisible = totals.Any(d => d.Bar != null);
        Bars.Drawable = new BiometricPlot(report.History.First, report.History.Last, [], diary: totals);
        SemanticProperties.SetDescription(Bars, $"{Compare.SelectedItem} logged by day. Only complete totals are plotted.");
    }

    private void SelectDay(DateOnly day)
    {
        if (report == null || day == selected || day < report.History.First || day > end) return;
        selected = day;
        ShowDay();
    }

    private void ShowDay()
    {
        if (report == null) return;
        foreach (var chart in new[] { Trend, Bars })
        {
            if (chart.Drawable is BiometricPlot plot) plot.Selected = selected;
            chart.Invalidate();
        }
        var point = daily.FirstOrDefault(r => r.Day == selected);
        Amount.Text = point == null ? "—" : $"{point.Amount} {point.Unit}";
        When.Text = $"{selected:MMM d} · " + (point?.Time ?? $"No {Unit.SelectedItem} reading");
        var total = totals[selected.DayNumber - report.History.First.DayNumber];
        DayLabel.Text = $"{selected:MMM d} · {total.Measure.Name}";
        Total.Text = total.Display;
        Coverage.Text = total.Coverage + (totals.Any(t => !t.Total.IsComplete) ? " · Partial days omitted from bars" : "");
        var items = readings.Where(r => r.Day == selected).ToArray();
        Selected.Text = $"{selected:ddd, MMM d} · {items.Length} {(items.Length == 1 ? "reading" : "readings")}";
        Previous.IsEnabled = selected > report.History.First;
        Next.IsEnabled = selected < end;
        Entries.Clear();
        if (items.Length == 0)
        {
            var empty = new Label { Text = "No readings on this date.", Margin = new Thickness(0, 6) };
            empty.SetDynamicResource(StyleProperty, "Caption");
            Entries.Add(empty);
        }
        foreach (var reading in items)
        {
            var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 6 };
            var values = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
            values.Add(new Label { Text = $"{reading.Amount} {reading.Unit}", FontAttributes = FontAttributes.Bold, FontSize = 17 });
            var context = new Label { Text = reading.Description };
            context.SetDynamicResource(StyleProperty, "Caption");
            values.Add(context);
            if (reading.Note.Length > 0) values.Add(new Label { Text = reading.Note, FontSize = 15 });
            row.Add(values, 0);
            var edit = new Button { Text = "Edit", AutomationId = "EditBiometric", Padding = new Thickness(10, 0), VerticalOptions = LayoutOptions.Center };
            edit.SetDynamicResource(StyleProperty, "SecondaryButton");
            SemanticProperties.SetDescription(edit, $"Edit {type.Name}, {reading.Description}");
            edit.Clicked += async (_, _) => await EditAsync(reading);
            row.Add(edit, 1);
            Entries.Add(row);
        }
    }

    private void StepClicked(object? sender, EventArgs e) => SelectDay(selected.AddDays(sender == Previous ? -1 : 1));

    private async void PeriodClicked(object? sender, EventArgs e)
    {
        selected = end = DateOnly.FromDayNumber(Math.Clamp(end.DayNumber + (sender == Earlier ? -days : days),
            DateOnly.MinValue.DayNumber, DateOnly.MaxValue.DayNumber));
        await LoadAsync();
    }

    private async void RangeClicked(object? sender, EventArgs e)
    {
        days = sender == Week ? 7 : sender == Month ? 30 : 90;
        await LoadAsync();
    }

    private void UnitChanged(object? sender, EventArgs e)
    {
        if (updating || report == null || Unit.SelectedIndex < 0) return;
        DrawReadings();
        ShowDay();
    }

    private void CompareChanged(object? sender, EventArgs e)
    {
        if (updating || report == null || Compare.SelectedIndex < 0) return;
        DrawDiary();
        ShowDay();
    }

    private async void CalendarClicked(object? sender, EventArgs e) =>
        await OpenAsync(new DiaryCalendarPage(diary, end, d => selected = end = d, CalendarMode.Health));

    private async void AddClicked(object? sender, EventArgs e) => await EditAsync(null);

    private Task EditAsync(BiometricReading? reading) => OpenAsync(type.Metric == BioMetric.Weight
        ? new CheckInPage(diary, selected)
        : new BiometricEditorPage(diary, selected, type.Metric, reading, Unit.SelectedItem as string, d =>
        {
            selected = d;
            if (d < BiometricHistory.Start(end, days) || d > end) end = d;
        }));

    private async Task OpenAsync(ContentPage page)
    {
        if (opening) return;
        opening = true;
        try { await Navigation.PushAsync(page); }
        finally { opening = false; }
    }
}
