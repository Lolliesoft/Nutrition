using Android.Content;

namespace CalorieContext.Mobile;

public partial class WeeklyReportPage : ContentPage
{
    private readonly WeeklyReport report;
    private bool ready;
    private bool saving;

    private readonly ConnectedHealth connection;
    private ActivityReportRow[] activityRows = [];

    internal WeeklyReportPage(WeeklyReport report, DiaryStore diary, ConnectedHealth connection)
    {
        this.report = report;
        this.connection = connection;
        InitializeComponent();
        WeekDates.Text = report.DateRange;
        FoodSummary.Text = report.FoodSummary;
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
        _ = new ConnectedPanel(this, connection, ClearActivity, token => LoadActivityAsync(diary, token));
        ready = true;
    }

    private void ClearActivity()
    {
        ActivityCard.IsVisible = IncludeActivity.IsToggled = false;
        activityRows = [];
        BindableLayout.SetItemsSource(ActivityRows, null);
        ActivitySource.Text = null;
    }

    private async Task LoadActivityAsync(DiaryStore diary, CancellationToken token)
    {
        var types = HealthMeasureInfo.Dashboard.Where(connection.Provider.Allowed).ToArray();
        if (types.Length == 0 || !HealthConnectSummary.InRange(report.End, DailyNavigation.Today)
            && report.End < DailyNavigation.Today) return;
        var goals = await Task.Run(diary.ReadActivityGoals, token);
        var week = await ActivityWeek.LoadAsync(report.End, DailyNavigation.Today, goals, types,
            (date, metrics, ct) => connection.ReadAsync(date, metrics, ct), token);
        if (token.IsCancellationRequested || !types.All(connection.Provider.Allowed)) return;
        activityRows = week.Report();
        BindableLayout.SetItemsSource(ActivityRows, activityRows);
        ActivitySource.Text = $"{connection.Provider.Name} · {connection.Source}" +
            (week.Series.Any(s => s.Days.Any(d => d.Reading?.State == HealthReadState.Failed))
                ? "\nSome readings could not be loaded." : "");
        ActivityCard.IsVisible = true;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private void SectionsChanged(object? sender, ToggledEventArgs e)
    {
        if (!ready)
            return;
        WaterCard.IsVisible = IncludeWater.IsToggled;
        WeightCard.IsVisible = IncludeWeight.IsToggled;
        Notice.IsVisible = false;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || Platform.CurrentActivity is not MainActivity activity)
            return;
        bool water = IncludeWater.IsToggled;
        bool weight = IncludeWeight.IsToggled;
        var activitySnapshot = IncludeActivity.IsToggled && ActivityCard.IsVisible ? activityRows : [];
        var source = ActivitySource.Text;
        IncludeActivity.IsEnabled = false;
        saving = true;
        Options.IsEnabled = SavePdf.IsEnabled = false;
        Notice.IsVisible = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            if (await AndroidFileDocument.SavePdfAsync(activity, $"CalorieContext-Weekly-report-{report.End:yyyy-MM-dd}.pdf",
                stream => WeeklyReportPdf.Write(report, water, weight, activitySnapshot, source, stream)))
                ShowNotice("Weekly report PDF saved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.RuntimeException)
        {
            ShowNotice("The weekly report could not be saved. Try another location.");
        }
        finally
        {
            saving = false;
            IncludeActivity.IsEnabled = true;
            Options.IsEnabled = SavePdf.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private void ShowNotice(string message)
    {
        Notice.Text = message;
        Notice.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
