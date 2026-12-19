using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class PeriodReviewPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private readonly ConnectedHealth connection;
    private readonly ConnectedPanel panel;
    private readonly ReviewWeek mode;
    private readonly bool monthly;
    private ReviewPeriod selected;
    private ReviewPeriod other;
    private RecapData? current;
    private RecapData? previous;
    private ActivityWeek? watch;
    private HealthMeasureInfo[] allowed = [];
    private HealthSourcePlan? plan;
    private int generation;
    private bool binding;
    private string? source;

    internal PeriodReviewPage(DiaryStore diary, DailyNavigation navigation, ReviewWeek mode, DateOnly end, bool monthly)
    {
        this.diary = diary;
        this.navigation = navigation;
        this.mode = mode;
        this.monthly = monthly;
        connection = navigation.Connection;
        InitializeComponent();
        Title = monthly ? "Monthly review" : "Compare weeks";
        TitleLabel.Text = monthly ? "Month at a glance" : "Daily averages";
        MonthNav.IsVisible = Consistency.IsVisible = MonthRows.IsVisible = monthly;
        WeekNav.IsVisible = ComparisonRows.IsVisible = !monthly;
        var today = DailyNavigation.Today;
        MonthDate.MaximumDate = today.ToDateTime(TimeOnly.MinValue);
        selected = monthly ? ReviewPeriod.Month(end, today) : ReviewPeriod.Completed(end, mode, today);
        if (!monthly)
        {
            var last = ReviewPeriod.Completed(today, mode, today);
            Earlier.MaximumDate = Later.MaximumDate = last.Last.ToDateTime(TimeOnly.MinValue);
            if (selected.First.DayNumber < 7) selected = last;
            other = ReviewPeriod.Week(selected.First.AddDays(-1), mode);
        }
        Export.SetAvailable(RecapSections.Weight, false);
        Export.SetAvailable(RecapSections.Health, false);
        Export.Create = CreateDocument;
        Export.Attach(ReviewScroll);
        SetDates();
        MonthDate.DateSelected += DateChanged;
        Earlier.DateSelected += DateChanged;
        Later.DateSelected += DateChanged;
        panel = new ConnectedPanel(this, connection, ClearWatch, ReadAsync);
    }

    private void SetDates()
    {
        binding = true;
        if (monthly)
        {
            MonthDate.Date = selected.First.ToDateTime(TimeOnly.MinValue);
            BackMonth.IsEnabled = selected.First > DateOnly.FromDateTime(MonthDate.MinimumDate ?? DateTime.MinValue);
            ForwardMonth.IsEnabled = selected.Last < DailyNavigation.Today;
            ForwardMonth.Opacity = ForwardMonth.IsEnabled ? 1 : .35;
            BackMonth.Opacity = BackMonth.IsEnabled ? 1 : .35;
            Dates.Text = selected.Label;
            Hint.Text = selected.Last.Day < DateTime.DaysInMonth(selected.Last.Year, selected.Last.Month)
                ? "Month to date · includes today" : "Full calendar month";
            Explanation.Text = "Tap an average or workout total for daily values. Only complete days count toward averages.";
            Export.Filename = $"CalorieContext-Monthly-review-{selected.First:yyyy-MM}.pdf";
        }
        else
        {
            Earlier.Date = other.Last.ToDateTime(TimeOnly.MinValue);
            Later.Date = selected.Last.ToDateTime(TimeOnly.MinValue);
            Dates.Text = $"A   {other.Label}\nB   {selected.Label}";
            Hint.Text = mode == ReviewWeek.Rolling ? "Select two end dates for completed seven-day periods." :
                $"{ReviewPeriod.Choices[(int)mode]} · choose any day in each completed week.";
            Explanation.Text = "Change from A to B uses complete daily averages or total workout minutes. Goals use each date’s target.";
        }
        binding = false;
    }

    private async void DateChanged(object? sender, DateChangedEventArgs args)
    {
        if (binding || sender is not DatePicker { Date: DateTime value }) return;
        var day = DateOnly.FromDateTime(value);
        var next = monthly ? ReviewPeriod.Month(day, DailyNavigation.Today) : ReviewPeriod.Completed(day, mode, DailyNavigation.Today);
        bool first = sender == Earlier;
        if (next == (first ? other : selected)) { SetDates(); return; }
        if (first) other = next;
        else selected = next;
        await LoadAsync();
    }

    private async void MoveMonth(object? sender, EventArgs args)
    {
        selected = ReviewPeriod.Month(selected.First.AddMonths(sender == BackMonth ? -1 : 1), DailyNavigation.Today);
        await LoadAsync();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        generation++;
        current = previous = null;
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => Export.Close() || base.OnBackButtonPressed();

    private async Task LoadAsync()
    {
        int request = ++generation;
        current = previous = null;
        Report.IsVisible = Export.IsVisible = false;
        SetDates();
        panel.Refresh();
        Status.IsVisible = true;
        var a = other;
        var b = selected;
        if (!monthly && a.First <= b.Last && b.First <= a.Last)
        {
            Status.Text = "These weeks overlap. Choose dates at least seven days apart.";
            return;
        }
        Status.Text = "Loading diary…";
        try
        {
            var pair = await Task.Run(() => (diary.ReadRecap(b), monthly ? null : diary.ReadRecap(a)));
            if (request != generation) return;
            (current, previous) = pair;
            Status.IsVisible = false;
            Report.IsVisible = true;
            Export.IsVisible = monthly;
            ShowData(null, null);
            panel.Refresh();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            if (request == generation) Status.Text = "Couldn’t load these dates. Choose another period or reopen the report.";
        }
    }

    private void ShowData(ActivityWeek? currentWatch, ActivityWeek? previousWatch)
    {
        if (current == null) return;
        var rows = current.Stats(currentWatch);
        if (previous == null)
        {
            Food.Text = current.FoodSummary;
            Consistency.Text = current.Consistency(mode);
            MonthRows.Show(rows, date => navigation.OpenRecapDayAsync(this, date));
            return;
        }
        Food.Text = $"Food logged    A  {previous.Logged}/7 days    B  {current.Logged}/7 days";
        ComparisonRows.Clear();
        var before = previous.Stats(previousWatch);
        foreach (var (a, b) in before.Zip(rows))
        {
            var line = new BoxView { HeightRequest = 1 };
            line.SetDynamicResource(BoxView.ColorProperty, "Divider");
            ComparisonRows.Add(line);
            var heading = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
            heading.Add(new Label { Text = a.Name, FontAttributes = FontAttributes.Bold, FontSize = 15 });
            var change = new Label { Text = b.ChangeFrom(a), FontAttributes = FontAttributes.Bold, FontSize = 14 };
            change.SetDynamicResource(Label.TextColorProperty, "Accent");
            heading.Add(change, 1);
            ComparisonRows.Add(heading);
            var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
            grid.Add(Column(a, "A", "WaterAccent", "WaterSurface"));
            grid.Add(Column(b, "B", "Accent", "AccentSurface"), 1);
            ComparisonRows.Add(grid);
        }
    }

    private static Border Column(RecapStat stat, string column, string accent, string surface)
    {
        var number = new Label { Text = $"{column}   {stat.Value}", FontSize = 16, FontAttributes = FontAttributes.Bold };
        number.SetDynamicResource(Label.TextColorProperty, accent);
        var box = new Border
        {
            StrokeThickness = 0, Padding = new Thickness(9, 7),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            Content = new VerticalStackLayout { Spacing = 3, Children =
            {
                number, new Label { Text = stat.Coverage, FontSize = 13 },
                new Label { Text = stat.Goal, IsVisible = stat.Goal.Length > 0, FontSize = 13 }
            } }
        };
        box.SetDynamicResource(BackgroundColorProperty, surface);
        return box;
    }

    private void ReadClicked(object? sender, EventArgs args) => panel.Refresh(manual: true);

    private bool HasRecentDays => selected.CanRead(DailyNavigation.Today) || !monthly && other.CanRead(DailyNavigation.Today);

    private void ClearWatch()
    {
        if (watch != null) ShowData(null, null);
        watch = null;
        plan = null;
        allowed = [];
        source = null;
        Export.SetAvailable(RecapSections.Connected, false);
        Read.IsVisible = current != null && HasRecentDays && connection.Provider.Available &&
            HealthMeasureInfo.Dashboard.Any(connection.Provider.Allowed);
        Availability.Text = current == null ? "" : !HasRecentDays ? "Connected data covers only the most recent 28 days." :
            Read.IsVisible ? "Activity and sleep depend on available readings in the last 28 days." : "No connected activity or sleep access.";
    }

    private async Task ReadAsync(CancellationToken token)
    {
        if (current == null || !HasRecentDays) return;
        var types = HealthMeasureInfo.Dashboard.Where(connection.Provider.Allowed).ToArray();
        if (types.Length == 0) return;
        int request = generation;
        var sources = connection.Plan;
        var today = DailyNavigation.Today;
        var a = other;
        var b = selected;
        Read.IsVisible = false;
        Availability.Text = "Checking activity and sleep…";
        async Task<ActivityWeek> Get(ReviewPeriod period)
        {
            var goals = await Task.Run(() => diary.ReadActivityHistory(period.First, period.Last), token);
            return await ActivityWeek.LoadRangeAsync(period.First, period.Last, today, goals, types,
                (day, measures, ct) => connection.ReadAsync(day, measures, ct), token);
        }
        var recent = await Get(b);
        var prior = monthly ? null : await Get(a);
        if (request != generation || token.IsCancellationRequested || sources != connection.Plan ||
            !types.All(connection.Provider.Allowed)) return;
        plan = sources;
        allowed = types;
        watch = recent;
        source = $"{connection.Provider.Name} · {connection.Label(types)}" +
            (types.Select(i => sources.Id(i.Metric)).Distinct().Count() > 1
             ? "\n" + string.Join(" · ", types.Select(i => $"{i.Name} ({connection.Label(i.Metric)})")) : "") +
            "\nOnly the latest 28 days are available. Sleep uses the wake date.";
        if (recent.Series.Concat(prior?.Series ?? []).Any(s => s.Days.Any(d => d.Reading?.State == HealthReadState.Failed)))
        {
            source += " Some readings could not be loaded.";
            Read.IsVisible = true;
        }
        Availability.Text = source;
        ShowData(recent, prior);
        Export.SetAvailable(RecapSections.Connected, recent.Series.Any(s => s.Count > 0));
    }

    private ReviewDocument CreateDocument(RecapSections sections)
    {
        if (current == null) throw new InvalidOperationException("Reopen this review.");
        if (sections.HasFlag(RecapSections.Connected) && (plan != connection.Plan || watch == null ||
            !connection.Provider.Available || !allowed.All(connection.Provider.Allowed)))
        {
            ClearWatch();
            throw new InvalidOperationException("Health Connect access changed. Review your choices before saving.");
        }
        return ReviewDocument.Build(current, sections, mode: mode, connected: watch, source: source);
    }
}
