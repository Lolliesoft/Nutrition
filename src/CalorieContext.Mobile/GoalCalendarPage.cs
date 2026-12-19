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
    private int day = 6, generation;
    private DateOnly end;
    private DiaryWeek? week;

    internal GoalCalendarPage(DiaryStore diary, DailyNavigation navigation, DateOnly end)
    {
        Title = "Goal calendar";
        this.diary = diary;
        this.navigation = navigation;
        connection = navigation.Connection;
        this.end = end;
        var top = new Grid { ColumnDefinitions = [new(48), new(GridLength.Star), new(48)] };
        previous.SetDynamicResource(StyleProperty, "DateStep");
        next.SetDynamicResource(StyleProperty, "DateStep");
        SemanticProperties.SetDescription(previous, "Previous seven days");
        SemanticProperties.SetDescription(next, "Next seven days");
        previous.Clicked += async (_, _) => await LoadAsync(DiaryWeek.Shift(this.end, -1));
        next.Clicked += async (_, _) => await LoadAsync(DiaryWeek.Shift(this.end, 1));
        top.Add(previous);
        top.Add(range, 1);
        top.Add(next, 2);
        matrix.ColumnDefinitions.Add(new(GridLength.Star));
        for (int i = 0; i < 7; i++) matrix.ColumnDefinitions.Add(new(new GridLength(.44, GridUnitType.Star)));
        var key = new Label { Text = "↑ Above    = At target    ↓ Below    — Missing    · No goal\nSelect a date to see amounts and targets.", FontSize = 13 };
        key.SetDynamicResource(StyleProperty, "Caption");
        note.SetDynamicResource(StyleProperty, "Caption");
        refresh.SetDynamicResource(StyleProperty, "SecondaryButton");
        open.Clicked += async (_, _) =>
        {
            if (!open.IsEnabled || week == null) return;
            open.IsEnabled = false;
            try { await navigation.OpenDiaryAsync(this, week.Days[day].Date); }
            finally { open.IsEnabled = true; }
        };
        Content = new ScrollView { Content = new VerticalStackLayout
        {
            Padding = new Thickness(14, 12), Spacing = 12,
            Children = { top, matrix, key, note, refresh, selected, details, open }
        } };
        panel = new(this, connection, () => Show(null), LoadConnectedAsync);
        refresh.Clicked += (_, _) => panel.Refresh(manual: true);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync(end);
    }

    protected override void OnDisappearing()
    {
        generation++;
        week = null;
        base.OnDisappearing();
    }

    private async Task LoadAsync(DateOnly last)
    {
        int id = ++generation;
        end = last;
        week = null;
        range.Text = DiaryWeek.FormatRange(last);
        previous.IsEnabled = last > DiaryWeek.FirstWeekEnd;
        next.IsEnabled = last < DailyNavigation.Today;
        Show(null);
        try
        {
            var snapshot = await Task.Run(() => diary.ReadWeek(last));
            if (generation != id) return;
            week = snapshot;
            Show(null);
            panel.Refresh();
        }
        catch (Exception error) when (error is IOException or SqliteException or InvalidDataException)
        {
            if (generation == id) note.Text = "Unable to load this week. Try another date.";
        }
    }

    private async Task LoadConnectedAsync(CancellationToken token)
    {
        var current = week;
        var plan = connection.Plan;
        var types = HealthMeasureInfo.Dashboard.Where(connection.Provider.Allowed).ToArray();
        if (current == null || types.Length == 0 || !InRange()) return;
        note.Text = "Checking activity and sleep…";
        var goals = await Task.Run(() => diary.ReadActivityHistory(DiaryWeek.FirstDay(end), end), token);
        var live = await ActivityWeek.LoadAsync(end, DailyNavigation.Today, goals, types,
            (date, metrics, ct) => connection.ReadAsync(date, metrics, ct), token);
        if (!token.IsCancellationRequested && current == week && plan == connection.Plan && types.All(connection.Provider.Allowed))
            Show(live);
    }

    private bool InRange() => end >= DailyNavigation.Today.AddDays(1 - HealthConnectSummary.HistoryDays)
        && DiaryWeek.FirstDay(end) <= DailyNavigation.Today;

    private void Show(ActivityWeek? live)
    {
        matrix.Clear();
        matrix.RowDefinitions.Clear();
        details.Clear();
        open.IsVisible = week != null;
        refresh.IsVisible = week != null && InRange() && connection.Provider.Available && HealthMeasureInfo.Dashboard.Any(connection.Provider.Allowed)
            && !connection.AutoRefresh && live == null;
        selected.Text = "";
        note.Text = "Loading…";
        if (week == null) return;
        var rows = GoalRow.Create(week, live);
        matrix.RowDefinitions.Add(new(GridLength.Auto));
        matrix.Add(new Label { Text = "Day", VerticalOptions = LayoutOptions.Center, FontAttributes = FontAttributes.Bold });
        for (int i = 0; i < 7; i++)
        {
            int index = i;
            var date = week.Days[i].Date;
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
        note.Text = "Each day uses its saved targets. Calories exclude activity adjustments." +
            (!InRange() ? " Connected data is limited to the last 28 days." : live == null ? " Activity and sleep require Health Connect." :
                $" Activity and sleep · {connection.Label(live.Series.Select(s => ConnectedOverview.Info(s.Metric)))}");
        selected.Text = week.Days[day].Date.ToString("dddd, MMM d");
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
}
