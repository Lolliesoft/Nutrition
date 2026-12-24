using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record DailyMetricRow(int Index, DiaryNutrientTotal Total)
{
    public string Name => Total.Nutrient.Name;
    public string Amount => Total.Amount;
    public bool Partial => Total.Coverage != null;
    public string? Coverage => Total.Coverage;
    public string Description => $"Compare {Name} over time";
}

public partial class NutritionHistoryPage : ContentPage
{
    private readonly DiaryStore store;
    private readonly bool daily;
    private readonly ConnectedHealth? connection;
    internal PremiumFeature RequiredAccess => daily ? PremiumFeature.Diary :
        connection == null ? PremiumFeature.Progress : PremiumFeature.Health;
    private readonly HealthMeasureInfo? initialReading;
    private readonly int[] lengths;
    private HealthMeasureInfo[] types = [];
    private CancellationTokenSource? pending;
    private bool ready;
    private const string MetricKey = "history.nutrient";
    private const string LengthKey = "history.period";

    private ChartPin? activePin;
    internal NutritionHistoryPage(DiaryStore store, DateOnly end, bool daily = false, int? index = null, ConnectedHealth? connection = null, int? days = null,
        HealthMeasureInfo? initialReading = null)
    {
        (this.store, this.daily, this.connection) = (store, daily, connection);
        this.initialReading = initialReading;
        InitializeComponent();
        lengths = connection == null ? HistoryComparison.Lengths : [7, 14];
        SpanChoice.ItemsSource = lengths.Select(n => $"{n} days").ToArray();
        SpanChoice.SelectedIndex = connection == null ? Math.Max(0, Array.IndexOf(lengths, days ?? Preferences.Default.Get(LengthKey, 7))) : 0;
        if (connection == null)
        {
            Metric.ItemsSource = HistoryComparison.Metrics.Select(m => m.Name).ToArray();
            Metric.SelectedIndex = Math.Clamp(index ?? Preferences.Default.Get(MetricKey, 0), 0, HistoryComparison.Metrics.Length - 1);
        }
        else
        {
            Title = "Connected history";
            End.MinimumDate = DailyNavigation.Today.AddDays(1 - HealthConnectSummary.HistoryDays).ToDateTime(TimeOnly.MinValue);
            End.MaximumDate = DateTime.Today;
        }
        End.Date = end.ToDateTime(TimeOnly.MinValue);
        Filters.IsVisible = !daily;
        DayList.IsVisible = daily;
        if (daily) { Title = "Daily nutrition"; Through.Text = "Logged on"; }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (connection != null && Window != null)
        {
            Window.Stopped += Stop;
            Window.Resumed += Resume;
        }
        Resume(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (connection != null && Window != null)
        {
            Window.Stopped -= Stop;
            Window.Resumed -= Resume;
        }
        Stop(this, EventArgs.Empty);
        base.OnDisappearing();
    }

    private void Stop(object? sender, EventArgs e)
    {
        ready = false;
        pending?.Cancel();
        Pairs.IsVisible = false;
        Pairs.ItemsSource = null;
        Chart.Drawable = null;
        Peak.Text = "";
        Heading.Text = Latest.Text = Earlier.Text = Change.Text = Note.Text = Status.Text = "";
    }

    private void Resume(object? sender, EventArgs e)
    {
        if (connection != null)
        {
            ready = false;
            var old = types.ElementAtOrDefault(Metric.SelectedIndex) ?? initialReading;
            types = HealthMeasureInfo.All.Where(t => connection.Provider.Available && connection.Provider.Allowed(t)).ToArray();
            Metric.ItemsSource = types.Select(t => t.Name).ToArray();
            if (types.Length == 0) { Status.Text = "Allow read access in Health Connect to view history."; return; }
            if (old != null && !types.Contains(old))
            {
                Metric.SelectedIndex = -1;
                Status.Text = $"Access to {old.Name} is off. Choose another reading or review Health Connect permissions.";
                ready = true;
                return;
            }
            Metric.SelectedIndex = Math.Max(0, Array.IndexOf(types, old));
        }
        ready = true;
        Changed(this, EventArgs.Empty);
    }

    private async void DetailClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: DailyMetricRow row } button || !button.IsEnabled) return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
        button.IsEnabled = false;
        try { await Navigation.PushAsync(new NutritionHistoryPage(store, DateOnly.FromDateTime(End.Date ?? DateTime.Today), index: row.Index)); }
        finally { button.IsEnabled = true; }
    }

    private async void PinClicked(object? sender, EventArgs e)
    {
        if (activePin is not { } choice || !Pin.IsEnabled) return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
        Pin.IsEnabled = false;
        try
        {
            var layout = await Task.Run(() => store.ChangeOverview(p => p.TogglePin(choice)));
            if (activePin == choice) Pin.Text = layout.Pins.Contains(choice) ? "Unpin" : "Pin";
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not update pins", "Pin up to six charts. Remove one under Progress → Arrange and try again.", "OK"); }
        finally { Pin.IsEnabled = true; }
    }

    private async void Changed(object? sender, EventArgs e)
    {
        if (!ready || Metric.SelectedIndex < 0 || SpanChoice.SelectedIndex < 0) return;
        pending?.Cancel();
        using var request = pending = new CancellationTokenSource();
        var token = request.Token;
        int index = Metric.SelectedIndex, length = lengths[SpanChoice.SelectedIndex];
        var date = DateOnly.FromDateTime(End.Date ?? DateTime.Today);
        activePin = null;
        Pin.IsVisible = false;
        Pairs.IsVisible = false;
        DayList.ItemsSource = null;
        Status.Text = "Reading history…";
        try
        {
            if (daily)
            {
                var foods = await Task.Run(() => store.ReadDay(date), token);
                if (token.IsCancellationRequested) return;
                Status.Text = foods.Count == 0 ? "No foods logged for this day."
                    : $"{foods.Count} logged · Select a nutrient to compare periods. Partial values show the known subtotal.";
                DayList.ItemsSource = DiaryNutrientTotal.ForFoods(foods, HistoryComparison.Metrics)
                    .Select((item, i) => new DailyMetricRow(i, item)).ToArray();
                return;
            }
            if (connection == null)
            {
                var nutrient = HistoryComparison.Metrics[index];
                Preferences.Default.Set(MetricKey, index);
                Preferences.Default.Set(LengthKey, length);
                if (date.DayNumber + 1 < length * 2) { Status.Text = "Choose a later end date to compare two full periods."; return; }
                var (result, layout) = await Task.Run(() => (store.ReadComparison(date, length, nutrient), store.ReadOverviewSettings()), token);
                if (token.IsCancellationRequested) return;
                activePin = new(nutrient.Name, length);
                Pin.Text = layout.Pins.Contains(activePin) ? "Unpin" : "Pin";
                Pin.IsVisible = true;
                Status.Text = "Two consecutive periods";
                Show(result, nutrient.Name, (n, _) => DiaryTargets.Format(n, nutrient.Unit), false);
            }
            else
            {
                var info = types[index];
                var source = connection.Plan.Id(info.Metric);
                var unit = info.Metric == HealthMeasure.Weight
                    ? await Task.Run(() => store.ReadBodyProfile().Unit, token) : WeightUnit.Kilograms;
                var result = await HistoryComparison.ForConnectionAsync(date, length, DailyNavigation.Today, info, unit,
                    (day, metrics, ct) => connection.ReadAsync(day, metrics, ct), token);
                if (token.IsCancellationRequested) return;
                if (source != connection.Plan.Id(info.Metric) || !connection.Provider.Allowed(info))
                {
                    Status.Text = "Access or source changed. Reopen history to refresh.";
                    return;
                }
                Status.Text = $"{connection.Label(info.Metric)} · Read only · Last {HealthConnectSummary.HistoryDays} days available";
                Show(result, info.Name, (n, second) => new HealthValue(n, [], Diastolic: second).Format(info.Metric, unit),
                    info.Metric == HealthMeasure.BloodPressure);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
        { if (!token.IsCancellationRequested) Status.Text = "Couldn’t load history. Reopen this page to try again."; }
        finally { if (pending == request) pending = null; }
    }

    private void Show(HistoryComparison report, string title, Func<double, double?, string> format, bool paired)
    {
        string Description(HistoryPoint[] days, double? mean)
        {
            string average = mean.HasValue ? format(mean.Value, days.Average(x => x.Second)) : "—";
            string dates = days[0].Day.Year != days[^1].Day.Year || days[0].Day.Year != report.Current[^1].Day.Year
                ? $"{days[0].Day:MMM d, yy} – {days[^1].Day:MMM d, yy}" : $"{days[0].Day:MMM d} – {days[^1].Day:MMM d}";
            return $"{dates}  ·  {average}  ({days.Count(d => d.Value.HasValue)}/{days.Length})";
        }
        Heading.Text = $"{title} · daily averages";
        Latest.Text = Description(report.Current, report.CurrentAverage);
        Earlier.Text = Description(report.Prior, report.PriorAverage);
        Change.Text = report.ChangePercent is double change && !paired
            ? $"{(Math.Abs(change) < .05 ? "0" : change.ToString("+0.#;-0.#;0"))}% from previous period"
            : paired ? "Both numbers are shown below. Chart uses systolic readings." : "Percent change needs data in both periods and a nonzero prior average.";
        string target = report.Reference is double goal ? $"Current daily reference · {format(goal, null)}\n" : "";
        Note.Text = target + (connection == null
            ? "Averages use only days with a value for every logged food. Partial totals appear below."
            : "Averages use days with a reading. Your source app controls which dates and readings are available.");
        int step = HistoryComparison.GroupSize(report.Current.Length);
        if (step > 1) Note.Text += $" Chart bars average up to {step} days. Individual dates are listed below.";
        double high = report.Peak;
        Plot.IsVisible = high > 0;
        Peak.Text = paired ? $"{high:0.#}" : format(high, null);
        FirstDay.Text = step == 1 ? "Day 1" : $"Days 1–{step}";
        LastDay.Text = $"Day {report.Current.Length}";
        Chart.Drawable = new PeriodPlot(report, Latest.TextColor, Earlier.TextColor, high);
        Chart.Invalidate();
        SemanticProperties.SetDescription(Chart, $"{Heading.Text}. {Latest.Text}. Previous {Earlier.Text}.");
        Pairs.ItemsSource = report.Pairs;
        Pairs.IsVisible = true;
    }

    internal sealed class PeriodPlot(HistoryComparison report, Color current, Color prior, double high) : IDrawable
    {
        private readonly double?[] now = HistoryComparison.Bars(report.Current);
        private readonly double?[] before = HistoryComparison.Bars(report.Prior);
        public void Draw(ICanvas canvas, RectF rect)
        {
            if (rect.Width <= 0 || rect.Height <= 0 || high <= 0 || now.Length == 0) return;
            float step = rect.Width / now.Length;
            canvas.StrokeColor = prior.WithAlpha(.22f);
            for (int i = 0; i <= 4; i++)
                canvas.DrawLine(rect.Left, rect.Top + rect.Height * i / 4, rect.Right, rect.Top + rect.Height * i / 4);
            for (int i = 0; i < now.Length; i++)
            {
                Bar(before.ElementAtOrDefault(i), prior, .06f);
                Bar(now[i], current, .49f);
                void Bar(double? value, Color color, float offset)
                {
                    if (!value.HasValue) return;
                    float h = Math.Max(1, (float)(value.Value / high * (rect.Height - 3)));
                    canvas.FillColor = color;
                    canvas.FillRectangle(rect.Left + step * (i + offset), rect.Bottom - h, step * .41f, h);
                }
            }
        }
    }
}
