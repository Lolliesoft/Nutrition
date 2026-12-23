using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WeeklyReportPage : ContentPage
{
    private WeeklyReport report;
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private bool reload;
    private bool opening;
    private ActivityWeek? connected;

    private readonly ConnectedHealth connection;
    private readonly ConnectedPanel live;
    private HealthSourcePlan? shownPlan;
    private HealthMeasureInfo[] allowed = [];
    private ActivityReportRow[] activityRows = [];

    internal WeeklyReportPage(WeeklyReport report, DiaryStore diary, DailyNavigation navigation)
    {
        this.diary = diary;
        this.report = report;
        this.navigation = navigation;
        connection = navigation.Connection;
        InitializeComponent();
        Export.Filename = $"CalorieContext-Weekly-report-{report.End:yyyy-MM-dd}.pdf";
        Export.Create = CreateDocument;
        Export.Attach(ReviewScroll);
        ShowReport();
        live = new ConnectedPanel(this, connection, ClearActivity, token => LoadActivityAsync(diary, token));
    }

    private void ShowReport()
    {
        WeekDates.Text = report.DateRange;
        FoodSummary.Text = report.Summary.Period.First > DailyNavigation.Today ? "Upcoming week" :
            report.End > DailyNavigation.Today ? "Week in progress" : report.End == DailyNavigation.Today ? "Through today" : "Completed week";
        RecapCard.IsVisible = report.Recap != null;
        if (report.Recap is { } recap)
        {
            RecapTitle.Text = recap.Headline;
            Highlights.Text = string.Join("\n", recap.SummaryLines);
            Highlights.IsVisible = Highlights.Text.Length > 0;
        }
        WorkoutCard.Show(report.Workouts, report.Energy);
        WorkoutFoodCard.IsVisible = report.Insights != null;
        WorkoutFood.Show(report.Insights, day => navigation.OpenRecapDayAsync(this, day));
        CoverageNote.Text = WeeklyReport.CoverageDescription;
        BindableLayout.SetItemsSource(NutritionRows, report.Nutrients);
        TargetSummary.Text = report.TargetSummary;
        TargetSummary.IsVisible = report.TargetSummary is not null;
        ComparisonNote.Text = report.ComparisonSummary;
        BindableLayout.SetItemsSource(ChangeRows, report.Changes);
        WaterSummary.Text = report.WaterSummary;
        BindableLayout.SetItemsSource(WaterRows, report.Water);
        WeightSummary.Text = report.WeightSummary;
        WeightTarget.Text = report.WeightTarget;
        WeightTarget.IsVisible = report.WeightTarget is not null;
        WeightProgress.Text = report.WeightGoalProgress;
        WeightProgress.IsVisible = report.WeightGoalProgress is not null;
        BindableLayout.SetItemsSource(WeightRows, report.Weights);
        HealthCard.IsVisible = report.Health.Length > 0;
        HealthNote.Text = WeeklyReport.HealthDescription;
        BindableLayout.SetItemsSource(HealthRows, report.Health);
        Export.SetAvailable(RecapSections.Health, report.Health.Any(r => r.Name != "Recorded activity"));
        ShowStats();
    }

    private void ReadWeekClicked(object? sender, EventArgs e) => live.Refresh(manual: true);

    private void ClearActivity()
    {
        if (connected != null)
        {
            connected = null;
            ShowStats();
        }
        Export.SetAvailable(RecapSections.Connected, false);
        ActivityCard.IsVisible = false;
        allowed = [];
        shownPlan = null;
        ReadWeek.IsVisible = !connection.AutoRefresh && connection.Provider.Available &&
            HealthMeasureInfo.ChartTypes.Any(connection.Provider.Allowed) && report.Summary.Period.CanRead(DailyNavigation.Today);
        activityRows = [];
        BindableLayout.SetItemsSource(ActivityRows, null);
        ActivitySource.Text = null;
    }

    private async Task LoadActivityAsync(DiaryStore diary, CancellationToken token)
    {
        var plan = connection.Plan;
        var types = HealthMeasureInfo.ChartTypes.Where(connection.Provider.Allowed).ToArray();
        if (types.Length == 0 || !report.Summary.Period.CanRead(DailyNavigation.Today)) return;
        var first = DateOnly.FromDayNumber(Math.Max(0, report.End.DayNumber - 13));
        var goals = await Task.Run(() => diary.ReadActivityHistory(first, report.End), token);
        var week = await ActivityWeek.LoadAsync(report.End, DailyNavigation.Today, goals, types,
            (date, metrics, ct) => connection.ReadAsync(date, metrics, ct), token);
        var previous = DiaryWeek.FirstDay(report.End).DayNumber < 7 ? null :
            await ActivityWeek.LoadAsync(report.End.AddDays(-7), DailyNavigation.Today, goals, types,
                (date, metrics, ct) => connection.ReadAsync(date, metrics, ct), token);
        if (token.IsCancellationRequested || plan != connection.Plan || !types.All(connection.Provider.Allowed)) return;
        shownPlan = plan;
        allowed = types;
        ReadWeek.IsVisible = false;
        activityRows = week.Compare(previous);
        connected = week;
        ShowStats();
        Export.SetAvailable(RecapSections.Connected, activityRows.Length > 0);
        BindableLayout.SetItemsSource(ActivityRows, activityRows);
        ActivitySource.Text = $"{connection.Provider.Name} · {connection.Label(types)}" +
            (types.Select(i => plan.Id(i.Metric)).Distinct().Count() > 1
                ? "\n" + string.Join(" · ", types.Select(i => $"{i.Name} ({connection.Label(i.Metric)})")) : "") +
            (week.Series.Concat(previous?.Series ?? []).Any(s => s.Days.Any(d => d.Reading?.State == HealthReadState.Failed))
                ? "\nSome readings could not be loaded." : "");
        ActivityCard.IsVisible = true;
    }

    private void ShowStats() => DailyStats.Show(report.Summary.Stats(connected), day => navigation.OpenRecapDayAsync(this, day));

    protected override bool OnBackButtonPressed() => Export.Close() || base.OnBackButtonPressed();

    private ReviewDocument CreateDocument(RecapSections sections)
    {
        if (sections.HasFlag(RecapSections.Connected) && (connected == null || shownPlan != connection.Plan ||
            !connection.Provider.Available || !allowed.All(connection.Provider.Allowed)))
        {
            ClearActivity();
            throw new InvalidOperationException("Health Connect access changed. Review your choices before saving.");
        }
        return ReviewDocument.Build(report.Summary, sections, report, connected: connected, source: ActivitySource.Text,
            activityRows: activityRows);
    }

    private async void CompareClicked(object? sender, EventArgs e) => await OpenAsync(false);
    private async void MonthClicked(object? sender, EventArgs e) => await OpenAsync(true);

    private async Task OpenAsync(bool monthly)
    {
        if (opening) return;
        opening = true;
        try
        {
            var mode = await Task.Run(() => diary.ReadOverviewSettings().Week);
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PushAsync(new PeriodReviewPage(diary, navigation, mode, report.End, monthly));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        { await DisplayAlertAsync("Review", "Couldn’t open this period. Try again.", "OK"); }
        finally { opening = false; }
    }

    private async void BudgetClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try { await Navigation.PushAsync(new TargetBudgetPage(diary, report.Summary.Period, navigation)); }
        finally { opening = false; }
    }

    private async void PlanClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try
        {
            var plan = await Task.Run(diary.ReadWeekPlanning);
            if (Navigation.NavigationStack.LastOrDefault() == this)
            {
                reload = true;
                await Navigation.PushAsync(new WeekPlanningPage(diary, plan, report.Summary));
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        { await DisplayAlertAsync("Plan next week", "Couldn’t read your goals. Try again.", "OK"); }
        finally { opening = false; }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!reload) return;
        reload = false;
        Export.IsEnabled = false;
        try
        {
            report = await Task.Run(() => diary.ReadWeeklyReport(report.End));
            ShowReport();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        { await DisplayAlertAsync("Weekly report", "Couldn’t refresh your goals. Reopen this report.", "OK"); }
        finally { Export.IsEnabled = true; }
    }
}
