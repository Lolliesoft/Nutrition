using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class PersonalInsightsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private readonly DateOnly end;
    private readonly HistoryPlot plot;
    private readonly InsightMetric[] choices = Enum.GetValues<InsightMetric>().Where(m => m < InsightMetric.Calories).ToArray();
    private InsightMetric[] comparisons = [];
    private InsightSummary? report;
    private DateOnly start, selected;
    private int days = 7;
    private bool visible, alternate, configuring;
    private CancellationTokenSource? request;
    private ConnectedHealth Connection => navigation.Connection;

    internal PersonalInsightsPage(DiaryStore diary, DailyNavigation navigation)
    {
        this.diary = diary;
        this.navigation = navigation;
        end = navigation.Day > DailyNavigation.Today ? DailyNavigation.Today : navigation.Day;
        InitializeComponent();
        plot = new(Plot, Previous, Next, false);
        First.ItemsSource = choices.Select(InsightSummary.Name).ToArray();
        First.SelectedIndex = 0;
        ConfigureSecond();
        UseDevice.IsToggled = Connection.AutoRefresh && Connection.Provider.Available;
        First.SelectedIndexChanged += async (_, _) =>
        {
            if (First.SelectedIndex < 0) return;
            ConfigureSecond();
            await Reload();
        };
        Second.SelectedIndexChanged += async (_, _) => { if (!configuring) await Reload(); };
        UseDevice.Toggled += async (_, _) => await Reload();
    }

    private void ConfigureSecond()
    {
        configuring = true;
        var keep = Second.SelectedIndex >= 0 ? comparisons[Second.SelectedIndex] : InsightMetric.Calories;
        comparisons = Enum.GetValues<InsightMetric>().Where(m => m != choices[First.SelectedIndex])
            .OrderByDescending(m => m >= InsightMetric.Calories).ToArray();
        Second.ItemsSource = comparisons.Select(InsightSummary.Name).ToArray();
        Second.SelectedIndex = Math.Max(0, Array.IndexOf(comparisons, keep));
        configuring = false;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) { window.Stopped += Stop; window.Resumed += Resume; }
        Resume(null, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) { window.Stopped -= Stop; window.Resumed -= Resume; }
        Stop(null, EventArgs.Empty);
        base.OnDisappearing();
    }

    private async void Resume(object? sender, EventArgs e) { visible = true; await Reload(); }
    private void Stop(object? sender, EventArgs e) { visible = false; Clear(); }

    private void Clear()
    {
        request?.Cancel();
        request = null;
        report = null;
        Results.IsVisible = false;
        plot.Clear();
        Detail.Text = Observation.Text = Sources.Text = Status.Text = ShowFirst.Text = ShowSecond.Text = "";
    }

    private async void PeriodClicked(object? sender, EventArgs e)
    {
        days = sender == Week ? 7 : sender == Fortnight ? 14 : 28;
        await Reload();
    }

    private async void RefreshClicked(object? sender, EventArgs e) => await Reload(true);

    private static void Highlight(Button button, bool active)
    {
        button.SetDynamicResource(BackgroundColorProperty, active ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
    }

    private async Task Reload(bool refresh = false)
    {
        Clear();
        if (!visible || First.SelectedIndex < 0 || Second.SelectedIndex < 0) return;
        var x = choices[First.SelectedIndex];
        var y = comparisons[Second.SelectedIndex];
        int count = days;
        start = BiometricHistory.Start(end, count);
        Highlight(Week, count == 7);
        Highlight(Fortnight, count == 14);
        Highlight(Month, count == 28);
        Dates.Text = $"{start:MMM d} – {end:MMM d, yyyy}";
        var source = Connection.SourceId;
        var provider = Connection.Provider;
        bool connected = provider.Available && UseDevice.IsToggled;
        UseDevice.IsEnabled = provider.Available;
        Origin.Text = connected ? $"Health Connect · {Connection.Source}" : "Use Health Connect";
        Basis.Text = x == InsightMetric.Sleep && y >= InsightMetric.Calories
            ? "Sleep by wake date and food logged the day before."
            : "Paired by local date. Sleep uses the wake date.";
        Basis.Text += " Saved readings take priority. Food totals require a value for every logged item.";
        using var pending = request = new();
        var token = pending.Token;
        Status.Text = "Matching daily records…";
        try
        {
            var window = await Task.Run(() => diary.ReadInsightWindow(end, count), token);
            token.ThrowIfCancellationRequested();
            var remote = new Dictionary<(DateOnly, InsightMetric), InsightValue>();
            var permitted = new Dictionary<InsightMetric, HealthMeasureInfo>();
            bool incomplete = false;
            var today = DailyNavigation.Today;
            var zone = TimeZoneInfo.Local;
            if (connected)
            {
                foreach (var key in new[] { x, y })
                    if (InsightWindow.ProviderType(key) is { } type && provider.Allowed(type)) permitted[key] = type;
                var from = WorkoutReview.First(end, count, today);
                if (from <= end && permitted.ContainsKey(InsightMetric.Sleep))
                {
                    var range = new HealthDay(HealthDay.For(from.AddDays(-1), zone).Start, HealthDay.For(end, zone).End);
                    try
                    {
                        var batch = await provider.ReadNightsAsync(range, source, token);
                        token.ThrowIfCancellationRequested();
                        incomplete = batch.Partial;
                        foreach (var n in SleepInsights.Create(batch.Sessions, from, end, DateTimeOffset.Now, zone, source).Nights)
                            remote[(n.Day, InsightMetric.Sleep)] = new(n.Hours, n.Session.Source.Name);
                    }
                    catch (Exception ex) when (ex is IOException or TimeoutException) { incomplete = true; }
                }
                var needed = permitted.Values.Where(i => i != HealthMeasureInfo.Sleep).ToArray();
                for (var date = from; needed.Length > 0 && date <= end; date = date.AddDays(1))
                {
                    token.ThrowIfCancellationRequested();
                    var readings = await Connection.ReadAsync(date, needed, token, refresh);
                    foreach (var reading in readings)
                    {
                        if (reading.State == HealthReadState.Failed) incomplete = true;
                        if (reading is not { State: HealthReadState.Available, Value: { } value }) continue;
                        var key = permitted.Single(p => p.Value == reading.Info).Key;
                        double? amount = key switch
                        {
                            InsightMetric.Weight => HealthConnectSummary.WeightFor(reading, date, zone, window.Unit)?.Amount,
                            InsightMetric.ActiveCalories => value.Number / 1000,
                            _ => value.Number
                        };
                        if (amount is double n) remote[(date, key)] = new(n, value.Sources);
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            if (source != Connection.SourceId || permitted.Values.Any(i => !provider.Allowed(i)))
            {
                remote.Clear();
                incomplete = true;
            }
            var result = window.Compare(x, y, remote);
            int matches = result.Pairs.Length;
            Status.Text = $"{matches} of {end.DayNumber - start.DayNumber + 1} days matched" +
                (incomplete ? " · Some connected readings unavailable" : "");
            if (matches == 0)
            {
                Status.Text += $". Choose another pair or add {InsightSummary.Name(x).ToLowerInvariant()} and {InsightSummary.Name(y).ToLowerInvariant()} records.";
                if (x is InsightMetric.Steps or InsightMetric.ActiveCalories or InsightMetric.HeartRate ||
                    y is InsightMetric.Steps or InsightMetric.ActiveCalories or InsightMetric.HeartRate)
                    Status.Text += " For device data, enable Health Connect access and sync your fitness app.";
                return;
            }
            report = result;
            alternate = false;
            ShowFirst.Text = $"{InsightSummary.Name(x)}\n{result.Format(x, result.Pairs.Average(p => p.First.Number))}";
            ShowSecond.Text = $"{InsightSummary.Name(y)}\n{result.Format(y, result.Pairs.Average(p => p.Second.Number))}";
            Observation.Text = result.Observation();
            Results.IsVisible = true;
            Draw();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is SqliteException or InvalidDataException or IOException or TimeoutException)
        {
            if (!token.IsCancellationRequested) Status.Text = "Couldn’t read this period. Refresh to try again.";
        }
        finally { if (request == pending) request = null; }
    }

    private void ChartClicked(object? sender, EventArgs e) { alternate = sender == ShowSecond; Draw(); }

    private void Draw()
    {
        if (report is not { } current) return;
        Highlight(ShowFirst, !alternate);
        Highlight(ShowSecond, alternate);
        var points = current.Pairs.Select(p => new DatedReading(p.Day, (alternate ? p.Second : p.First).Number)).ToArray();
        plot.Show(start, end, points, index =>
        {
            var p = current.Pairs[index];
            selected = current.PriorFood ? p.Day.AddDays(-1) : p.Day;
            Detail.Text = $"{p.Day:ddd, MMM d}\n{current.Format(current.First, p.First.Number)} · {current.Format(current.Second, p.Second.Number)}";
            Sources.Text = $"{p.First.Source}  /  {p.Second.Source}";
            OpenDiary.Text = $"Open diary · {selected:MMM d}  ›";
        });
    }

    private async void DiaryClicked(object? sender, EventArgs e)
    {
        if (!visible || report == null || Navigation.NavigationStack.FirstOrDefault() is not HealthPage health) return;
        var day = selected;
        await Navigation.PopAsync(false);
        await navigation.OpenDiaryAsync(health, day);
    }

    private async void ConnectClicked(object? sender, EventArgs e)
    {
        if (visible) await Navigation.PushAsync(new HealthConnectPage(diary, end, Connection));
    }
}
