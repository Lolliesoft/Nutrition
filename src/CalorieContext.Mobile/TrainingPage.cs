using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class TrainingPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private readonly ConnectedHealth connection;
    private readonly ScrollView scroll = new();
    private readonly VerticalStackLayout body = new() { Padding = new Thickness(14, 10, 14, 24), Spacing = 10 };
    private TrainingSnapshot snapshot = null!;
    private TrainingReadings? readings;
    private CancellationTokenSource? pending;
    private DateOnly end;
    private int length = 7, tab, version;
    private string? activity;
    private bool opening;

    internal TrainingPage(DiaryStore diary, DailyNavigation navigation, DateOnly end)
    {
        this.diary = diary;
        this.navigation = navigation;
        this.end = end;
        connection = navigation.Connection;
        Title = "Workout vs. rest";
        scroll.Content = body;
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.All, Children = { scroll } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        ++version;
        pending?.Cancel();
        readings = null;
        body.Clear();
        base.OnDisappearing();
    }

    private async Task LoadAsync()
    {
        int request = ++version;
        pending?.Cancel();
        readings = null;
        if (end > DailyNavigation.Today) end = DailyNavigation.Today;
        body.Clear();
        body.Add(Note("Reading saved workouts and diary…"));
        try
        {
            var result = await Task.Run(() => diary.ReadTraining(end, length));
            if (request != version) return;
            snapshot = result;
            if (activity != null && !result.Report.Activities.Contains(activity)) activity = null;
            ShowReport();
        }
        catch (Exception error) when (error is SqliteException or IOException or InvalidDataException)
        {
            if (request != version) return;
            body.Clear();
            body.Add(Note("Could not read this diary period."));
            body.Add(Tap("Try again", LoadAsync));
        }
    }

    private void ShowReport()
    {
        body.Clear();
        var period = snapshot.Report.Current(activity);
        var range = new Grid { ColumnDefinitions = [new(new GridLength(46)), new(), new(new GridLength(46))], ColumnSpacing = 4 };
        var back = Tap("‹", () => Move(-length));
        var forward = Tap("›", () => Move(length));
        SemanticProperties.SetDescription(back, "Earlier period");
        SemanticProperties.SetDescription(forward, "Later period");
        back.IsEnabled = period.First > DateOnly.MinValue;
        forward.IsEnabled = end < DailyNavigation.Today;
        range.Add(back);
        var title = Strong(period.Range, 16);
        title.HorizontalTextAlignment = TextAlignment.Center;
        range.Add(title, 1);
        range.Add(forward, 2);
        body.Add(range);
        body.Add(Row(Tap("7 days", () => Resize(7), length == 7), Tap("30 days", () => Resize(30), length == 30)));
        var modes = new[] { "Compare", "Trends", "Watch", "Adjust" };
        body.Add(Row(modes.Select((text, i) => Tap(text, () =>
        {
            if (tab == 3 && i != 3) readings = null;
            tab = i;
            ShowReport();
            return Task.CompletedTask;
        }, tab == i, 14)).ToArray()));
        if (tab != 3 && snapshot.Report.Activities.Length != 0)
        {
            var options = snapshot.Report.Activities;
            var picker = new Picker
            {
                Title = "Workout type", AutomationId = "TrainingActivity",
                ItemsSource = new[] { "All workout types" }.Concat(options).ToArray(),
                SelectedIndex = Array.IndexOf(options, activity) + 1,
                HorizontalTextAlignment = TextAlignment.Center, FontSize = 16
            };
            SemanticProperties.SetHint(picker, "Choose an exercise to compare its days with rest days");
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (picker.SelectedIndex < 0 || picker.Parent == null) return;
                var selected = picker.SelectedIndex == 0 ? null : options[picker.SelectedIndex - 1];
                if (activity == selected) return;
                activity = selected;
                ShowReport();
            };
            body.Add(picker);
        }
        if (tab == 0) Overview(period);
        else if (tab == 1) Trends(period);
        else Watch(tab == 3 ? snapshot.Report.Current() : period, tab == 3);
        _ = scroll.ScrollToAsync(0, 0, false);

        Task Move(int amount)
        {
            end = DateOnly.FromDayNumber(Math.Clamp(end.DayNumber + amount, 0, DailyNavigation.Today.DayNumber));
            return LoadAsync();
        }

        Task Resize(int days)
        {
            if (length == days) return Task.CompletedTask;
            length = days;
            return LoadAsync();
        }
    }

    private void Overview(TrainingPeriod period)
    {
        var hero = Card(true);
        hero.Add(Row(Stat("Sessions", period.Sessions.Length.ToString()), Stat("Minutes", $"{period.Minutes:N0}"),
            Stat("Active kcal", TrainingStat.Number(period.Energy.Value))));
        hero.Add(Note(period.Coverage));
        if (period.Energy.Count < period.Sessions.Length)
            hero.Add(Note($"Active calories available for {period.Energy.Count} of {period.Sessions.Length} sessions. Total and unknown calories are excluded."));
        var nutrition = Card();
        nutrition.Add(Strong("Daily averages"));
        Comparison(nutrition, snapshot.Nutrition(period));
        nutrition.Add(Note("Counts in brackets are days with usable values. Missing or incomplete totals are skipped."));
        if (period.WorkoutDays.Length == 0)
            nutrition.Add(Note("Save a workout or confirm one from Health Connect to compare workout days."));
        else if (period.RestDays.Length == 0)
            nutrition.Add(Note("Every day has a saved workout. Try a longer period for rest days."));
        else if (activity != null)
        {
            var values = snapshot.Nutrition(period).Where(p => p.Workout.Count > 0 && p.Rest.Count > 0);
            var changes = values.Select(p => $"{p.Label.Split(' ')[0]} {p.Difference} {p.Label.Split(" · ")[1]}");
            if (changes.Any()) nutrition.Add(Note($"{activity} days minus rest days\n" + string.Join("  ·  ", changes)));
        }
        body.Add(Note("Rest means no saved workout. Meals cover the whole day. Mixed days count once per comparison. Planned food is excluded."));
        body.Add(Tap("Workout history", () => Open(new WorkoutHistoryPage(diary, connection, end))));
        var days = period.Included.Where(d => d.HasData).Reverse().ToArray();
        if (days.Length == 0) return;
        var review = Card();
        review.Add(Strong("Explore a day"));
        var pick = new Picker { ItemsSource = days.Select(d => d.Details).ToArray(), Title = "Diary date", SelectedIndex = 0 };
        review.Add(pick);
        var details = new VerticalStackLayout { Spacing = 6 };
        review.Add(details);
        pick.SelectedIndexChanged += (_, _) => Describe();
        Describe();
        void Describe()
        {
            if (pick.SelectedIndex < 0) return;
            var day = days[pick.SelectedIndex];
            details.Clear();
            details.Add(Strong(day.Food, 15));
            details.Add(Note($"Water · {TrainingStat.Number(day.WaterMl / (double)snapshot.Unit.Factor(), "0.##")} {snapshot.Unit.Symbol()}"));
            foreach (var item in day.Sessions) details.Add(Note(item.Description));
            details.Add(Tap("Open diary", () => navigation.OpenRecapDayAsync(this, day.Date)));
        }
    }

    private void Trends(TrainingPeriod period)
    {
        var old = snapshot.Report.Previous(activity);
        var trends = Card();
        trends.Add(Strong("Workout intensity"));
        trends.Add(Note($"Previous · {old?.Range ?? "Unavailable"}"));
        trends.Add(Values("Session totals", "Current", "Previous", true));
        trends.Add(Values("Minutes", $"{period.Minutes:N0}", TrainingStat.Number(old?.Minutes)));
        trends.Add(Values("Active kcal", period.Energy.Text("N0"), old?.Energy.Text("N0") ?? "—"));
        trends.Add(Values("Avg. bpm", period.HeartRate.Text("N0"), old?.HeartRate.Text("N0") ?? "—"));
        trends.Add(Values("kcal / min", period.Rate.Text("0.##"), old?.Rate.Text("0.##") ?? "—"));
        trends.Add(Note("Counts are sessions with readings. Pulse averages session means. The energy rate uses only minutes with recorded calories, which can include estimates."));
        var sessions = period.WorkoutDays.Select(d => (d.Date, Data: new TrainingPeriod([d], activity))).ToArray();
        if (sessions.Length > 0)
        {
            var trend = Card();
            trend.Add(Strong("By workout date"));
            trend.Add(Values("Day", "Avg. bpm", "kcal / min", true));
            double peak = sessions.Max(s => s.Data.Rate.Value ?? 0);
            foreach (var item in sessions)
            {
                trend.Add(Values($"{item.Date:MMM d}", TrainingStat.Number(item.Data.HeartRate.Value),
                    TrainingStat.Number(item.Data.Rate.Value, "0.##")));
                if (peak > 0 && item.Data.Rate.Value is double value)
                {
                    var bar = new ProgressBar { Progress = value / peak, HeightRequest = 5 };
                    bar.SetDynamicResource(ProgressBar.ProgressColorProperty, "WaterAccent");
                    SemanticProperties.SetDescription(bar, $"{item.Date:MMM d}, {value:0.##} kilocalories per minute");
                    trend.Add(bar);
                }
            }
            if (peak > 0) trend.Add(Note("Bars show energy per minute relative to the highest day here."));
        }
        body.Add(Strong("Week by week", 20));
        foreach (var week in snapshot.Report.Weeks(activity))
        {
            var tile = Card();
            tile.Add(Strong(week.Range + (week.Days.Length < 7 ? " · Partial" : "")));
            tile.Add(Note(week.Recap));
            tile.Add(Note($"Workout energy · {week.Energy.Text("N0")} kcal · Avg. pulse {week.HeartRate.Text("N0")} bpm"));
            tile.Add(Tap("Nutrition breakdown", async () =>
            {
                string text = string.Join("\n", snapshot.Nutrition(week).Select(p => $"{p.Label}    {p.ActiveText}  /  {p.RestText}"));
                await DisplayAlertAsync(week.Range, "Workout  /  Rest · days in brackets\n\n" + text, "Close");
            }));
        }
        body.Add(Note("Weeks end on the selected date. Daily averages include rest days and the selected workout days. Counts show logged days or sessions with energy or pulse."));
    }

    private void Watch(TrainingPeriod period, bool adjustments)
    {
        var provider = connection.Provider;
        if (!provider.Available || TrainingReadings.Measures.Any(i => !provider.Allowed(i) &&
            period.Days.Any(d => readings?.Reading(d.Date, i.Metric) != null))) readings = null;
        var header = Card(true);
        header.Add(Strong(adjustments ? "Calorie adjustments" : "Sleep & activity", 19));
        header.Add(Note(adjustments
            ? "Estimates use each day’s rule and one source of active calories. Only today’s Dashboard can add an allowance. Saved targets stay unchanged."
            : "Compare daily watch readings by saved workout dates. Sleep follows the date Health Connect reports. Daily pulse covers the full day."));
        var metrics = adjustments ? TrainingReadings.Measures.Where(i => i.Metric == HealthMeasure.ActiveEnergy).ToArray()
            : TrainingReadings.Measures;
        var available = provider.Available ? metrics.Where(provider.Allowed).ToArray() : [];
        int eligible = period.Days.Count(d => HealthConnectSummary.InRange(d.Date, DailyNavigation.Today));
        if (!provider.Available) header.Add(Note(provider.UnavailableMessage));
        else if (eligible == 0) header.Add(Note("Watch readings are available for the latest 28 days only."));
        else if (available.Length == 0) header.Add(Note("Allow read access in Health Connect to see these measurements."));
        else
        {
            var status = Note($"Up to {eligible} days within the last 28. Readings stay in memory.");
            header.Add(status);
            header.Add(Tap(readings == null ? "Load watch data" : "Refresh readings", () => LoadWatchAsync(status), true));
        }
        if (!adjustments && readings != null && available.Length > 0)
        {
            var compare = Card();
            compare.Add(Strong("Daily averages"));
            Comparison(compare, readings.Compare(period));
            compare.Add(Note("Counts are days with readings. Daily active calories may include workouts, so we keep them separate."));
        }
        if (provider.Available)
        {
            var sources = Card();
            sources.Add(Strong("Sources"));
            foreach (var info in metrics)
            {
                sources.Add(Strong($"{info.Name} · {connection.Label(info.Metric)}", 15));
                if (!provider.Allowed(info)) sources.Add(Note("Read access off"));
                else if (readings != null) sources.Add(Note(readings.Coverage(info.Metric)));
            }
            sources.Add(Tap("Manage sources", () => Open(new HealthConnectPage(diary,
                HealthConnectSummary.InRange(end, DailyNavigation.Today) ? end : DailyNavigation.Today, connection))));
        }
        if (!adjustments) return;
        var rules = Card();
        rules.Add(Strong("Rule history"));
        rules.Add(Note("Changes start the day you save them. Only the last rule for each date is kept."));
        foreach (var entry in snapshot.Goals.Allowances.Reverse())
            rules.Add(Note($"{entry.Start:MMM d, yyyy} · {Rule(entry.Rule)}"));
        if (snapshot.Goals.Allowances.Length == 0)
            rules.Add(Note("No dated changes for this period. Earlier settings have no start date."));
        rules.Add(Tap("Activity goals", async () =>
        {
            var request = version;
            var history = await Task.Run(() => diary.ReadActivityHistory());
            if (request == version) await Open(new ActivityGoalsPage(diary, history));
        }));
        var history = Card();
        history.Add(Strong("Daily estimates"));
        history.Add(Note("Saved workouts and Health Connect totals stay separate. Changes to check-ins or watch readings can change an estimate."));
        foreach (var d in period.Days.Reverse())
        {
            var active = readings?.Reading(d.Date, HealthMeasure.ActiveEnergy);
            var result = snapshot.Adjustment(d.Date, DailyNavigation.Today, active);
            history.Add(Strong($"{d.Date:MMM d} · {result}", 15));
            if (snapshot.Goals.On(d.Date).Allowance is { } rule && (snapshot.Goals.AllowanceChange(d.Date) != null || d.Date == DailyNavigation.Today))
            {
                double? kcal = rule.UseSavedWorkouts ? snapshot.Saved.GetValueOrDefault(d.Date)?.CompleteKcal : ActivityAllowance.ConnectedKcal(active);
                history.Add(Note($"{rule.SourceName} · Base {TrainingStat.Number(snapshot.Targets[d.Date])} kcal · Active {TrainingStat.Number(kcal)} kcal"));
            }
        }
        static string Rule(ActivityAllowance? rule) => rule == null ? "Off" :
            $"{rule.SourceName} · {rule.IncludedKcal:N0} kcal included · up to {rule.MaxExtraKcal:N0} kcal extra";
    }

    private async Task LoadWatchAsync(Label status)
    {
        if (pending != null || !await PremiumAccess.RequireAsync(this, PremiumFeature.Health)) return;
        var request = version;
        using var source = new CancellationTokenSource();
        pending = source;
        var token = source.Token;
        var plan = connection.Plan;
        var days = snapshot.Report.Current().Days.Where(d => HealthConnectSummary.InRange(d.Date, DailyNavigation.Today)).ToArray();
        var metrics = TrainingReadings.Measures.Where(i => (tab != 3 || i.Metric == HealthMeasure.ActiveEnergy)
            && connection.Provider.Allowed(i)).ToArray();
        var result = new TrainingReadings();
        body.IsEnabled = false;
        try
        {
            int i = 0;
            foreach (var day in days.Reverse())
            {
                status.Text = $"Reading {++i} of {days.Length} days…";
                var values = await connection.ReadAsync(day.Date, metrics, token, force: true);
                token.ThrowIfCancellationRequested();
                result.Add(day.Date, values);
            }
            if (request != version) return;
            readings = connection.Plan == plan && connection.Provider.Available && metrics.All(connection.Provider.Allowed)
                ? result : null;
            ShowReport();
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (request == version) status.Text = "Watch readings unavailable. Check access and try again.";
        }
        finally
        {
            pending = null;
            body.IsEnabled = true;
        }
    }

    private async Task Open(ContentPage page)
    {
        if (opening) return;
        if (page is HealthConnectPage && !await PremiumAccess.RequireAsync(this, PremiumFeature.Health)) return;
        opening = true;
        try { await Navigation.PushAsync(page); }
        finally { opening = false; }
    }

    private VerticalStackLayout Card(bool highlighted = false)
    {
        var stack = new VerticalStackLayout { Spacing = 8 };
        var card = new Border { Content = stack };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        if (highlighted) card.SetDynamicResource(BackgroundColorProperty, "WaterSurface");
        body.Add(card);
        return stack;
    }

    private static void Comparison(VerticalStackLayout card, TrainingPair[] pairs)
    {
        card.Add(Values("Daily", "Workout", "Rest", true));
        foreach (var pair in pairs) card.Add(Values(pair.Label, pair.ActiveText, pair.RestText));
    }

    private static Grid Values(string name, string current, string other, bool header = false)
    {
        var grid = new Grid { ColumnDefinitions = [new(new GridLength(1.23, GridUnitType.Star)), new(), new()], ColumnSpacing = 4 };
        grid.Add(header ? Strong(name, 14) : Note(name));
        var left = Strong(current, 14);
        if (!header) left.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
        left.HorizontalTextAlignment = TextAlignment.End;
        var right = Strong(other, 14);
        right.HorizontalTextAlignment = TextAlignment.End;
        grid.Add(left, 1);
        grid.Add(right, 2);
        return grid;
    }

    private static VerticalStackLayout Stat(string title, string text)
    {
        var caption = Note(title);
        caption.HorizontalTextAlignment = TextAlignment.Center;
        var amount = Strong(text, 21);
        amount.HorizontalTextAlignment = TextAlignment.Center;
        return new() { Spacing = 2, Children = { caption, amount } };
    }

    private static Grid Row(params View[] cells)
    {
        var grid = new Grid { ColumnSpacing = 5 };
        for (int i = 0; i < cells.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Add(cells[i], i);
        }
        return grid;
    }

    private static Label Strong(string text, int size = 17) =>
        new() { Text = text, FontAttributes = FontAttributes.Bold, FontSize = size, VerticalTextAlignment = TextAlignment.Center };

    private static Label Note(string text)
    {
        var label = new Label { Text = text, FontSize = 14, VerticalTextAlignment = TextAlignment.Center };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    private static Button Tap(string text, Func<Task> action, bool primary = false, int size = 15)
    {
        var button = new Button { Text = text, LineBreakMode = LineBreakMode.WordWrap, MinimumHeightRequest = 48,
            FontSize = size, Padding = new Thickness(3, 5) };
        button.SetDynamicResource(StyleProperty, primary ? "ActionButton" : "SecondaryButton");
        if (!primary) button.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        button.Clicked += async (_, _) =>
        {
            if (!button.IsEnabled) return;
            button.IsEnabled = false;
            try { await action(); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }
}
