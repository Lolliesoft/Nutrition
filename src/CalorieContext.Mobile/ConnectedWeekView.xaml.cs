namespace CalorieContext.Mobile;

public partial class ConnectedWeekView : ContentView
{
    private readonly Button[] buttons = new Button[DiaryWeek.DaysInWeek];
    private readonly DailyIntakeChart chart;
    private ConnectedPanel? panel;
    private DateOnly? end;
    private HealthMeasureInfo[] choices = [];
    private HealthMeasureInfo? selected;
    private ConnectedSeries? series;
    private bool binding;
    private bool compare;
    private DiaryWeek? nutrition;
    private ActivityGoalHistory goals = new(new(), []);

    public ConnectedWeekView()
    {
        InitializeComponent();
        NutritionMetric.ItemsSource = Enum.GetNames<ComparisonFood>();
        NutritionMetric.SelectedIndex = 0;
        chart = new(Format);
        Chart.Drawable = chart;
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button { BackgroundColor = Colors.Transparent, Padding = 0,
                MinimumWidthRequest = 0, AutomationId = $"ConnectedDay{i}" };
            button.Clicked += (_, _) => ShowDay(index);
            buttons[i] = button;
            Plot.Add(button, i, 0);
        }
    }

    private Func<SleepInsightsPage>? sleepPage;

    internal void Attach(Page owner, ConnectedHealth connection, DiaryStore diary)
    {
        sleepPage = () => new SleepInsightsPage(diary, connection, end ?? DailyNavigation.Today);
        panel = new(owner, connection, Clear, token => LoadAsync(connection, diary, token));
    }

    private async void SleepClicked(object? sender, EventArgs e)
    {
        if (sleepPage == null || !SleepReport.IsEnabled) return;
        SleepReport.IsEnabled = false;
        try { await Navigation.PushAsync(sleepPage()); }
        finally { SleepReport.IsEnabled = true; }
    }

    internal void SelectWeek(DateOnly? last)
    {
        end = last;
        panel?.Refresh();
    }

    internal void RefreshColors() => Chart.Invalidate();

    private void Clear()
    {
        IsVisible = Plot.IsVisible = Selection.IsVisible = false;
        series = null;
        nutrition = null;
        HideComparison();
        GoalNote.IsVisible = false;
        chart.Reference = null;
        chart.Days = [];
        chart.Average = null;
        Selection.Text = Average.Text = Note.Text = null;
        foreach (var button in buttons) SemanticProperties.SetDescription(button, null);
    }

    private void MetricChanged(object? sender, EventArgs e)
    {
        if (binding || Metric.SelectedIndex < 0 || Metric.SelectedIndex >= choices.Length) return;
        var info = choices[Metric.SelectedIndex];
        if (selected == info) return;
        selected = info;
        // Retain the measured chart height while the new data loads so a scrolled week
        // stays in place. Keep the previous readings out of the new measurement.
        panel?.Refresh(preserveLayout: true);
    }

    private string Format(double value) => series?.Metric == HealthMeasure.Sleep
        ? $"{(int)Math.Round(value * 60) / 60}:{(int)Math.Round(value * 60) % 60:00}" : series?.Unit == "km" ? $"{value:0.##}" :
        value is > 0 and < 1 ? "<1" : $"{value:0}";

    private async Task LoadAsync(ConnectedHealth connection, DiaryStore diary, CancellationToken token)
    {
        if (end is not { } last) return;
        var today = DailyNavigation.Today;
        SleepReport.IsVisible = connection.Provider.Allowed(HealthMeasureInfo.Sleep);
        choices = HealthMeasureInfo.ChartTypes.Where(connection.Provider.Allowed).ToArray();
        if (choices.Length == 0 || DiaryWeek.FirstDay(last) > today)
        {
            Clear();
            return;
        }
        var info = selected != null && choices.Contains(selected) ? selected : choices[0];
        selected = info;
        binding = true;
        var names = choices.Select(i => i.Name).ToArray();
        if (Metric.ItemsSource is not string[] previous || !previous.SequenceEqual(names))
            Metric.ItemsSource = names;
        Metric.SelectedIndex = Array.IndexOf(choices, info);
        binding = false;
        SourceLabel.Text = $"{connection.Provider.Name} · {connection.Label(info.Metric)}";
        Plot.Opacity = Selection.Opacity = Note.Opacity = 0;
        Plot.IsEnabled = false;
        Average.Text = "Loading readings…";
        GoalNote.IsVisible = false;
        IsVisible = true;
        HideComparison();
        var context = await Task.Run(() => (Goals: diary.ReadActivityHistory(DiaryWeek.FirstDay(last), last), Week: diary.ReadWeek(last)), token);
        var result = await ConnectedSeries.LoadAsync(last, today, info,
            (date, types, ct) => connection.ReadAsync(date, types, ct), token);
        if (token.IsCancellationRequested) return;
        if (!connection.Provider.Allowed(info))
        {
            Clear();
            return;
        }
        nutrition = context.Week;
        goals = context.Goals;
        series = result;
        CompareButton.IsVisible = result.Count > 0;
        ShowComparison();
        GoalNote.Text = result.GoalSummary(goals);
        GoalNote.IsVisible = GoalNote.Text.Length > 0;
        Plot.Opacity = Selection.Opacity = Note.Opacity = 1;
        bool failed = result.Days.Any(day => day.Reading?.State == HealthReadState.Failed);
        if (result.Display(result.Average) is not double average)
        {
            Plot.IsVisible = Selection.IsVisible = false;
            chart.Days = [];
            chart.Average = null;
            Average.Text = "No readings this week";
            Note.Text = failed ? $"Check {connection.Provider.Name} access and try again."
                : last < today.AddDays(1 - HealthConnectSummary.HistoryDays) ? "Connected charts cover the last 28 days."
                : $"Check your source and sync in {connection.Provider.Name}.";
            return;
        }

        var amount = result.Unit == "steps" ? $"{average:N0}" : Format(average);
        Average.Text = info.Metric == HealthMeasure.Sleep
            ? $"{HealthValue.Duration(TimeSpan.FromHours(average))} daily average"
            : $"{amount} {result.Unit} daily average";
        chart.Days = result.Days.Select(d => new DailyBar(d.Date, result.Display(d.Reading?.Value?.Number),
            d.Reading?.Value == null ? TrendCoverage.Unlogged : TrendCoverage.Complete,
            result.Display(goals.Goal(d.Date, info.Metric)))).ToArray();
        chart.Average = average;
        for (int i = 0; i < buttons.Length; i++)
        {
            var d = result.Days[i];
            SemanticProperties.SetDescription(buttons[i], $"{d.Date:D}. {d.Detail}{Target(d)}.");
        }
        Plot.IsEnabled = Plot.IsVisible = true;
        Chart.Invalidate();
        ShowDay(Array.FindLastIndex(result.Days, d => d.Reading?.Value != null));
        Note.Text = $"{result.Count} of 7 days with readings. Dotted line shows the average." +
            (GoalNote.IsVisible ? " Dashes show daily goals." : "") + " Tap a day for details."
            + (info.Metric == HealthMeasure.Sleep ? " Sleep is shown on the day you woke up." : "")
            + (failed ? " Some readings couldn’t load." : "");
    }

    private void HideComparison()
    {
        Comparison.IsVisible = CompareButton.IsVisible = false;
        BindableLayout.SetItemsSource(PairRows, null);
        PairedSummary.Text = GroupMeans.Text = null;
    }

    private void CompareClicked(object? sender, EventArgs e)
    {
        compare = !compare;
        ShowComparison();
    }

    private void FoodChanged(object? sender, EventArgs e) => ShowComparison();

    private void ShowComparison()
    {
        CompareButton.Text = compare ? "Hide nutrition comparison" : "Compare with nutrition";
        Comparison.IsVisible = compare && CompareButton.IsVisible;
        if (!Comparison.IsVisible || nutrition == null || series == null || NutritionMetric.SelectedIndex < 0) return;
        var food = (ComparisonFood)NutritionMetric.SelectedIndex;
        var result = HealthFoodComparison.Compare(series, nutrition.Days, food, goals);
        PairedSummary.Text = result.Summary;
        ComparedReading.Text = selected?.Name;
        ComparedNutrition.Text = food.ToString();
        PairTitles.IsVisible = result.Days.Length > 0;
        BindableLayout.SetItemsSource(PairRows, result.Days);
        GroupMeans.Text = result.Groups;
        GroupMeans.IsVisible = result.Groups.Length > 0;
    }

    private string Target(ConnectedDay day) =>
        series != null && goals.Goal(day.Date, series.Metric) is double target
            ? $" · Goal {ActivityGoals.Format(series.Metric, target)}" : "";

    private void ShowDay(int index)
    {
        if (series == null || index < 0) return;
        var d = series.Days[index];
        Selection.Text = $"{d.Date:ddd, MMM d} · {d.Detail}{Target(d)}";
        Selection.IsVisible = true;
    }
}
