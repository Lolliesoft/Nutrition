using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class SleepInsightsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ConnectedHealth connection;
    private readonly HistoryPlot chart;
    private readonly DateOnly end;
    private DateOnly first;
    private int days = 7;
    private SleepInsights? insights;
    private TrendDay[] diet = [];
    private ActivityGoals goals = new();
    private CancellationTokenSource? pending;
    private bool visible;

    internal SleepInsightsPage(DiaryStore diary, ConnectedHealth connection, DateOnly date)
    {
        InitializeComponent();
        this.diary = diary;
        this.connection = connection;
        end = HealthConnectSummary.InRange(date, DailyNavigation.Today) ? date : DailyNavigation.Today;
        chart = new(Plot, PreviousPoint, NextPoint, false);
        Metric.ItemsSource = new[] { "Sleep duration", "Bedtime", "Wake time" };
        Food.ItemsSource = Enum.GetNames<ComparisonFood>();
        Metric.SelectedIndex = Food.SelectedIndex = 0;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window != null)
        {
            Window.Stopped += Stop;
            Window.Resumed += Resume;
        }
        Resume(null, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (Window != null)
        {
            Window.Stopped -= Stop;
            Window.Resumed -= Resume;
        }
        Stop(null, EventArgs.Empty);
        base.OnDisappearing();
    }

    private void Stop(object? sender, EventArgs e)
    {
        visible = false;
        Clear();
    }

    private void Clear()
    {
        pending?.Cancel();
        pending = null;
        Report.IsVisible = Manage.IsVisible = false;
        insights = null;
        diet = [];
        Average.Text = Variation.Text = FocusValue.Text = Goal.Text = NightDetails.Text = PairSummary.Text = Groups.Text = Status.Text = "";
        BindableLayout.SetItemsSource(PairRows, null);
        chart.Clear();
    }

    private async void Resume(object? sender, EventArgs e)
    {
        visible = true;
        await LoadAsync();
    }

    private void ManageClicked(object? sender, EventArgs e)
    {
        if (!connection.Provider.Manage()) Status.Text = "Open Health Connect settings to enable sleep access.";
    }

    private async void PeriodClicked(object? sender, EventArgs e)
    {
        days = sender == Week ? 7 : sender == Fortnight ? 14 : 28;
        await LoadAsync();
    }

    private async void RefreshClicked(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        Clear();
        if (!visible) return;
        foreach (var (tab, span) in new[] { (Week, 7), (Fortnight, 14), (Month, 28) })
        {
            tab.SetDynamicResource(BackgroundColorProperty, days == span ? "Accent" : "AccentSurface");
            tab.SetDynamicResource(Button.TextColorProperty, days == span ? "AccentText" : "Accent");
        }
        var provider = connection.Provider;
        var today = DailyNavigation.Today;
        first = WorkoutReview.First(end, days, today);
        if (first > end) { Status.Text = "Choose a more recent date in Health Connect."; return; }
        Dates.Text = $"{first:MMM d} – {end:MMM d, yyyy}";
        SourceLabel.Text = connection.Source;
        if (!provider.Available || !provider.Allowed(HealthMeasureInfo.Sleep))
        {
            Manage.IsVisible = true;
            Status.Text = "Allow CalorieContext to read sleep in Health Connect to see your nights.";
            return;
        }
        Status.Text = "Reading sleep sessions…";
        using var request = pending = new CancellationTokenSource();
        var token = request.Token;
        var zone = TimeZoneInfo.Local;
        var source = connection.SourceId;
        var from = first;
        try
        {
            // Include the preceding evening for overnight sessions and filter by wake date.
            var range = new HealthDay(HealthDay.For(from.AddDays(-1), zone).Start, HealthDay.For(end, zone).End);
            var batch = await provider.ReadNightsAsync(range, source, token);
            token.ThrowIfCancellationRequested();
            var result = SleepInsights.Create(batch.Sessions, from, end, DateTimeOffset.Now, zone, source);
            var context = await Task.Run(() =>
            {
                var foodDays = new List<TrendDay>();
                for (var last = end.AddDays(-1); last >= from.AddDays(-1); last = last.AddDays(-7))
                {
                    token.ThrowIfCancellationRequested();
                    foodDays.AddRange(diary.ReadWeek(last).Days);
                }
                return (Goals: diary.ReadActivityGoals(), Days: foodDays.ToArray());
            }, token);
            token.ThrowIfCancellationRequested();
            if (source != connection.SourceId || !provider.Allowed(HealthMeasureInfo.Sleep))
            {
                Status.Text = "Access or source changed. Refresh to check again.";
                return;
            }
            int count = result.Nights.Length;
            Status.Text = $"{count} of {end.DayNumber - first.DayNumber + 1} nights recorded" + (batch.Partial ? " · Partial results" : "");
            if (count == 0)
            {
                Status.Text += ". Sync your fitness app or try All sources.";
                return;
            }
            insights = result;
            diet = context.Days;
            goals = context.Goals;
            Report.IsVisible = true;
            Average.Text = HealthValue.Duration(TimeSpan.FromHours(result.AverageHours!.Value));
            Goal.IsVisible = goals.SleepMinutes != null;
            if (goals.SleepMinutes is int goal)
                Goal.Text = $"{result.Nights.Count(n => n.Session.Duration.TotalMinutes >= goal)} of {count} reached {HealthValue.Duration(TimeSpan.FromMinutes(goal))}";
            static string Minutes(double? diff) => diff is double n ? $"{n:0} min" : "—";
            double? bedtime = result.Variation(n => n.BedMinute);
            Variation.Text = bedtime == null ? "Two consecutive nights are needed." :
                $"Bedtime {Minutes(bedtime)}  ·  Wake time {Minutes(result.Variation(n => n.WakeMinute))}";
            ShowTrend();
            ShowFood();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or SqliteException)
        {
            if (!token.IsCancellationRequested) Status.Text = "Couldn’t load sleep insights. Check access and refresh.";
        }
        finally { if (pending == request) pending = null; }
    }

    private void MetricChanged(object? sender, EventArgs e) => ShowTrend();
    private void FoodChanged(object? sender, EventArgs e) => ShowFood();

    private void ShowTrend()
    {
        if (insights is not { } report || Metric.SelectedIndex < 0) return;
        int mode = Metric.SelectedIndex;
        var points = report.Nights.Select(n => new DatedReading(n.Day, n.ChartValue(mode))).ToArray();
        chart.Show(first, end, points, index =>
        {
            var night = report.Nights[index];
            FocusValue.Text = $"{night.Day:ddd, MMM d} · {HealthValue.Duration(night.Session.Duration)}";
            NightDetails.Text = $"{night.Session.Start.LocalDateTime:MMM d} {night.Session.Start.LocalDateTime:t} – {night.Session.End.LocalDateTime:MMM d} {night.Session.End.LocalDateTime:t}\n{night.Session.Source.Name}";
        }, mode == 0 ? hours => $"{(int)Math.Round(hours * 60) / 60}:{(int)Math.Round(hours * 60) % 60:00}"
                     : minutes => TimeOnly.MinValue.AddMinutes(Math.Round(minutes)).ToString("HH:mm"));
    }

    private void ShowFood()
    {
        if (insights == null || Food.SelectedIndex < 0) return;
        var food = (ComparisonFood)Food.SelectedIndex;
        var compared = insights.Compare(diet, food, goals);
        FoodTitle.Text = food.ToString();
        PairSummary.Text = compared.Summary;
        Groups.Text = compared.Groups;
        Groups.IsVisible = Groups.Text.Length > 0;
        PairTitles.IsVisible = compared.Days.Length > 0;
        BindableLayout.SetItemsSource(PairRows, compared.Days.Reverse().ToArray());
    }
}
