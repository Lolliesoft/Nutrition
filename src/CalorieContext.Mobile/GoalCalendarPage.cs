using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class GoalCalendarPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private readonly ConnectedHealth connection;
    private readonly ConnectedPanel panel;
    private readonly Grid matrix = new() { ColumnSpacing = 3, RowSpacing = 4 };
    private readonly Label range = new() { FontSize = 17, FontAttributes = FontAttributes.Bold,
        HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Label note = new() { FontSize = 13 };
    private readonly Label selected = new() { FontSize = 18, FontAttributes = FontAttributes.Bold };
    private readonly VerticalStackLayout details = new() { Spacing = 6 };
    private readonly Button previous = new() { Text = "‹" }, next = new() { Text = "›" };
    private readonly Button refresh = new() { Text = "Read activity and sleep" };
    private readonly Button open = new() { Text = "Open diary" };
    private readonly Button seven = new() { Text = "Week", AutomationId = "GoalWeek" };
    private readonly Button four = new() { Text = "4 weeks", AutomationId = "GoalFourWeeks" };
    private readonly Picker measure = new() { Title = "Show goal", AutomationId = "GoalCalendarMeasure" };
    private readonly Label focus = new() { FontSize = 14, FontAttributes = FontAttributes.Bold };
    private bool binding;
    private string metric = "Calories";
    private int day = 6, generation;
    private GoalWindow window;
    private ReviewWeek? weekMode;
    private DateOnly Latest => ReviewPeriod.Week(DailyNavigation.Today, weekMode ?? ReviewWeek.Rolling).Last;
    private DiaryWeek[]? weeks;
    private ActivityWeek? activity;

    internal GoalCalendarPage(DiaryStore diary, DailyNavigation navigation, DateOnly end)
    {
        Title = "Goal calendar";
        this.diary = diary;
        this.navigation = navigation;
        connection = navigation.Connection;
        window = GoalWindow.Ending(end, false);
        var modes = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
        modes.Add(seven);
        modes.Add(four, 1);
        seven.Clicked += async (_, _) => { if (window.FourWeeks) await LoadAsync(GoalWindow.Ending(window.End, false)); };
        four.Clicked += async (_, _) => { if (!window.FourWeeks) await LoadAsync(GoalWindow.Ending(window.End, true)); };
        measure.SelectedIndexChanged += (_, _) =>
        {
            if (binding || measure.SelectedItem is not string name || metric == name) return;
            metric = name;
            Show(activity);
        };
        var top = new Grid { ColumnDefinitions = [new(48), new(GridLength.Star), new(48)] };
        previous.SetDynamicResource(StyleProperty, "DateStep");
        next.SetDynamicResource(StyleProperty, "DateStep");
        previous.Clicked += async (_, _) => await LoadAsync(window.Shift(-1, Latest));
        next.Clicked += async (_, _) => await LoadAsync(window.Shift(1, Latest));
        top.Add(previous);
        top.Add(range, 1);
        top.Add(next, 2);
        var key = new Label { Text = "↑ Above    = At target    ↓ Below    — Missing    · No goal\nSelect a date to see amounts and targets.", FontSize = 13 };
        key.SetDynamicResource(StyleProperty, "Caption");
        note.SetDynamicResource(StyleProperty, "Caption");
        refresh.SetDynamicResource(StyleProperty, "SecondaryButton");
        open.Clicked += async (_, _) =>
        {
            if (!open.IsEnabled || weeks == null ||
                Navigation.NavigationStack is not [ContentPage root, var current] || current != this) return;
            open.IsEnabled = false;
            try
            {
                // The Dashboard reloads its selected day on return. Progress must
                // be the visible root again before it can switch tabs.
                var target = window.First.AddDays(day);
                if (root is DiaryPage) navigation.SelectDay(target);
                await Navigation.PopAsync(false);
                if (root is not DiaryPage) await navigation.OpenDiaryAsync(root, target);
            }
            finally { open.IsEnabled = true; }
        };
        Content = new ScrollView { Content = new VerticalStackLayout
        {
            Padding = new Thickness(14, 12), Spacing = 12,
            Children = { modes, top, measure, matrix, focus, key, note, refresh, selected, details, open }
        } };
        panel = new(this, connection, () => Show(null), LoadConnectedAsync);
        refresh.Clicked += (_, _) => panel.Refresh(manual: true);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (weekMode == null)
        {
            int request = ++generation;
            try
            {
                var mode = await Task.Run(() => diary.ReadOverviewSettings().Week);
                if (generation != request) return;
                weekMode = mode;
                var selectedDate = window.End;
                window = GoalWindow.Ending(ReviewPeriod.Week(selectedDate, mode).Last, false);
                day = selectedDate.DayNumber - window.First.DayNumber;
            }
            catch (Exception error) when (error is SqliteException or IOException or InvalidDataException)
            { weekMode = ReviewWeek.Rolling; }
        }
        await LoadAsync(window);
    }

    protected override void OnDisappearing()
    {
        generation++;
        weeks = null;
        base.OnDisappearing();
    }

    private async Task LoadAsync(GoalWindow period)
    {
        int id = ++generation;
        if (window != period) day = period.Count * 7 - 1;
        window = period;
        weeks = null;
        range.Text = period.Label;
        foreach (var tab in new[] { seven, four })
        {
            bool active = (tab == four) == period.FourWeeks;
            tab.SetDynamicResource(BackgroundColorProperty, active ? "Accent" : "AccentSurface");
            tab.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(tab, tab.Text + (active ? ", selected" : ""));
        }
        previous.IsEnabled = period.First > DateOnly.MinValue;
        next.IsEnabled = period.End < Latest;
        SemanticProperties.SetDescription(previous, $"Previous {period.Count * 7} days");
        SemanticProperties.SetDescription(next, $"Next {period.Count * 7} days");
        Show(null);
        try
        {
            var snapshot = await Task.Run(() => diary.ReadGoalWindow(period));
            if (generation != id) return;
            weeks = snapshot;
            Show(null);
            panel.Refresh();
        }
        catch (Exception error) when (error is IOException or SqliteException or InvalidDataException)
        {
            if (generation == id) note.Text = "Unable to load these dates. Try another date.";
        }
    }

    private async Task LoadConnectedAsync(CancellationToken token)
    {
        var current = weeks;
        var period = window;
        var plan = connection.Plan;
        var types = HealthMeasureInfo.Dashboard.Where(connection.Provider.Allowed).ToArray();
        if (current == null || types.Length == 0 || !InRange()) return;
        note.Text = "Checking activity and sleep…";
        var goals = await Task.Run(() => diary.ReadActivityHistory(period.First, period.End), token);
        var series = new List<ConnectedSeries>();
        var today = DailyNavigation.Today;
        foreach (var week in current)
        {
            var live = await ActivityWeek.LoadAsync(week.Days[^1].Date, today, goals, types,
                (date, metrics, ct) => connection.ReadAsync(date, metrics, ct), token);
            series.AddRange(live.Series);
        }
        if (!token.IsCancellationRequested && current == weeks && plan == connection.Plan && types.All(connection.Provider.Allowed))
            Show(new(period.End, series.GroupBy(s => s.Metric)
                .Select(g => new ConnectedSeries(g.Key, g.SelectMany(s => s.Days).ToArray())).ToArray(), goals));
    }

    private bool InRange() => window.End >= DailyNavigation.Today.AddDays(1 - HealthConnectSummary.HistoryDays)
        && window.First <= DailyNavigation.Today;

    private void Show(ActivityWeek? live)
    {
        activity = live;
        measure.IsVisible = focus.IsVisible = false;
        matrix.Clear();
        matrix.ColumnDefinitions.Clear();
        matrix.RowDefinitions.Clear();
        details.Clear();
        open.IsVisible = weeks != null;
        refresh.IsVisible = weeks != null && InRange() && connection.Provider.Available && HealthMeasureInfo.Dashboard.Any(connection.Provider.Allowed)
            && !connection.AutoRefresh && live == null;
        selected.Text = "";
        note.Text = "Loading…";
        if (weeks == null) return;
        var rows = GoalWindow.Combine(weeks, live);
        if (window.FourWeeks)
            DrawMonth(rows, live);
        else
            DrawWeek(rows, live);
        note.Text = "Each day uses its saved targets. Calories exclude activity adjustments." +
            (!InRange() ? " Connected data is limited to the last 28 days." : live == null ? " Activity and sleep require Health Connect." :
                $" Activity and sleep · {connection.Label(live.Series.Select(s => ConnectedOverview.Info(s.Metric)))}" +
                (window.First < DailyNavigation.Today.AddDays(1 - HealthConnectSummary.HistoryDays) ? ". Only the latest 28 days are available." : ""));
        selected.Text = window.First.AddDays(day).ToString("dddd, MMM d");
        foreach (var row in rows)
        {
            var line = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 6 };
            line.Add(new Label { Text = row.Name, FontSize = 14 });
            line.Add(new Label { Text = row.Cells[day].Detail, HorizontalTextAlignment = TextAlignment.End,
                FontSize = 14, FontAttributes = FontAttributes.Bold }, 1);
            details.Add(line);
        }
        var coverage = rows.Where(r => r.Compared > 0).Select(r => $"{r.Name} {r.Reached}/{r.Compared}").ToArray();
        if (coverage.Length > 0)
        {
            var summary = new Label { Text = "Days at or above target, out of days with complete data\n" + string.Join(" · ", coverage) };
            summary.SetDynamicResource(StyleProperty, "Caption");
            details.Add(summary);
        }
    }

    private void DrawWeek(GoalRow[] rows, ActivityWeek? live)
    {
        matrix.ColumnDefinitions.Add(new(GridLength.Star));
        for (int i = 0; i < 7; i++) matrix.ColumnDefinitions.Add(new(new GridLength(.44, GridUnitType.Star)));
        matrix.RowDefinitions.Add(new(GridLength.Auto));
        matrix.Add(new Label { Text = "Day", VerticalOptions = LayoutOptions.Center, FontAttributes = FontAttributes.Bold });
        for (int i = 0; i < 7; i++)
        {
            int index = i;
            var date = window.First.AddDays(i);
            var button = new Button
            {
                Text = date.ToString("ddd")[..1] + "\n" + date.Day,
                FontSize = 13, Padding = 0, MinimumWidthRequest = 0, MinimumHeightRequest = 48,
                CornerRadius = 9, LineBreakMode = LineBreakMode.WordWrap, AutomationId = $"GoalDate{i}"
            };
            button.SetDynamicResource(BackgroundColorProperty, day == i ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, day == i ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, $"{date:D}" + (day == i ? ", selected" : ""));
            button.Clicked += (_, _) => { day = index; Show(live); };
            matrix.Add(button, i + 1);
        }
        foreach (var row in rows)
        {
            int y = matrix.RowDefinitions.Count;
            matrix.RowDefinitions.Add(new(GridLength.Auto));
            var label = new Label { Text = row.Name, FontSize = 13, VerticalOptions = LayoutOptions.Center };
            matrix.Add(label, 0, y);
            for (int i = 0; i < 7; i++)
            {
                var cell = row.Cells[i];
                var mark = new Label { Text = cell.Symbol, FontSize = 18, HeightRequest = 32,
                    VerticalTextAlignment = TextAlignment.Center, HorizontalTextAlignment = TextAlignment.Center };
                if (cell.Mark is GoalMark.NoGoal or GoalMark.Missing) mark.Opacity = .65;
                else mark.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
                mark.SetDynamicResource(BackgroundColorProperty, i == day ? "AccentSurface" : "WaterSurface");
                SemanticProperties.SetDescription(mark, $"{cell.Day:MMM d}, {row.Name}, {cell.Mark}, {cell.Detail}");
                var tap = new TapGestureRecognizer();
                int index = i;
                tap.Tapped += (_, _) => { day = index; Show(live); };
                mark.GestureRecognizers.Add(tap);
                matrix.Add(mark, i + 1, y);
            }
        }
    }

    private void DrawMonth(GoalRow[] rows, ActivityWeek? live)
    {
        var names = rows.Select(r => r.Name).ToArray();
        var current = rows.FirstOrDefault(r => r.Name == metric) ?? rows[0];
        binding = true;
        if (measure.ItemsSource is not string[] previousNames || !previousNames.SequenceEqual(names))
            measure.ItemsSource = names;
        measure.SelectedIndex = Array.IndexOf(rows, current);
        binding = false;
        measure.IsVisible = focus.IsVisible = true;
        focus.Text = current.Compared == 0 ? $"{current.Name} · No complete days with a goal" :
            $"{current.Name} · {current.Reached} of {current.Compared} days at or above target";
        matrix.RowDefinitions.Add(new(GridLength.Auto));
        for (int y = 0; y < 4; y++) matrix.RowDefinitions.Add(new(GridLength.Auto));
        for (int x = 0; x < 7; x++)
        {
            matrix.ColumnDefinitions.Add(new(GridLength.Star));
            matrix.Add(new Label { Text = window.First.AddDays(x).ToString("ddd"), FontSize = 12,
                HorizontalTextAlignment = TextAlignment.Center }, x, 0);
        }
        for (int i = 0; i < current.Cells.Length; i++)
        {
            int index = i;
            var cell = current.Cells[i];
            bool missing = cell.Mark is GoalMark.NoGoal or GoalMark.Missing;
            var date = new Button
            {
                Text = $"{cell.Day.Day}\n{cell.Symbol}", FontSize = 14, FontAttributes = FontAttributes.Bold,
                Padding = 0, MinimumWidthRequest = 0, MinimumHeightRequest = 54, CornerRadius = 11,
                LineBreakMode = LineBreakMode.WordWrap, AutomationId = $"MonthGoalDate{i}"
            };
            date.SetDynamicResource(BackgroundColorProperty, i == day ? "Accent" : missing ? "AccentSurface" : "WaterSurface");
            date.SetDynamicResource(Button.TextColorProperty, i == day ? "AccentText" : missing ? "Accent" : "WaterAccent");
            SemanticProperties.SetDescription(date, $"{cell.Day:D}, {current.Name}, {cell.Mark}, {cell.Detail}" + (i == day ? ", selected" : ""));
            date.Clicked += (_, _) => { day = index; Show(live); };
            matrix.Add(date, i % 7, 1 + i / 7);
        }
    }
}
