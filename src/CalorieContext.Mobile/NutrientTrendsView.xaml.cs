using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record NutrientAverageRow(NutrientTrendSeries Series, int LoggedDays)
{
    public string Name => Series.Goal.Nutrient.DisplayName;
    public string Amount => Series.Average.Amount is double value ? DiaryTargets.Format(value, Series.Goal.Nutrient.Unit) : "—";
    public string Coverage => $"{Series.Average.Days} of {LoggedDays} logged {(LoggedDays == 1 ? "day" : "days")} complete";
}

internal sealed record NutrientTrendDayRow(DailyNutrientTotal Day, AdvisorNutrient Nutrient)
{
    public string Date => Day.Date.ToString("ddd, MMM d");
    public string Amount => Day.Coverage switch
    {
        TrendCoverage.Unlogged => "No foods logged",
        TrendCoverage.Unavailable => "Nutrient data unavailable",
        TrendCoverage.Partial => $"Known subtotal {DiaryTargets.Format(Day.Logged.KnownTotal, Nutrient.Unit)}",
        _ => DiaryTargets.Format(Day.Logged.KnownTotal, Nutrient.Unit)
    };
    public string Coverage => $"{Day.Logged.KnownEntries:N0} of {Day.Logged.EntryCount:N0} "
        + (Day.Logged.EntryCount == 1 ? "food with data" : "foods with data");
    public string OpenDescription => $"{Day.Date:D}. {Nutrient.DisplayName}. {Amount}. "
        + (Day.Coverage == TrendCoverage.Unlogged ? "" : $"{Coverage}. ") + "Open diary.";
}

public partial class NutrientTrendsView : ContentView
{
    private readonly DailyIntakeChart drawable = new(static amount => amount is > 0 and < 0.01
        ? $"<{0.01:0.##}" : amount.ToString("0.##", CultureInfo.CurrentCulture));
    private readonly List<Button> chartButtons = [];
    private NutrientTrendReport? report;
    private IReadOnlyList<NutrientTrendSeries> periodSeries = [];
    private AdvisorNutrient? selectedNutrient;
    private int period = NutrientTrendReport.ShortPeriod;
    private bool updatingPicker;
    private bool scrollToLatest;

    public NutrientTrendsView()
    {
        InitializeComponent();
        Chart.Drawable = drawable;
        SelectPeriod(period);
    }

    internal event EventHandler? EndDateRequested;
    internal DiaryStore? Store { get; set; }
    private int insightVersion;

    internal FoodCatalog? Catalog { get; set; }

    private async void QualityClicked(object? sender, EventArgs e)
    {
        if (Store != null && Catalog != null && report != null && Navigation.NavigationStack.LastOrDefault() is TrendsPage)
            await Navigation.PushAsync(new NutritionQualityPage(Store, Catalog, report.End));
    }

    private void InsightsClicked(object? sender, EventArgs e) => ShowInsights(!Insights.IsVisible);

    private async void ReviewInsightClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: IntakePattern pattern } || Window?.Page is not { } page) return;
        var dates = pattern.Dates.Reverse().ToArray();
        var labels = dates.Select(d => d.ToString("ddd, MMM d, yyyy")).ToArray();
        var choice = await page.DisplayActionSheetAsync(pattern.Title, "Cancel", null, labels);
        int index = Array.IndexOf(labels, choice);
        if (index >= 0) DiaryRequested?.Invoke(dates[index]);
    }

    private async void ShowInsights(bool open)
    {
        int version = ++insightVersion;
        InsightsButton.Text = open ? "Nutrition insights  ▴" : "Nutrition insights  ▾";
        Insights.IsVisible = open;
        if (!open || report is not { } source || Store is not { } store) return;
        int span = period;
        InsightRange.Text = "Checking your diary…";
        InsightExplanation.Text = "";
        BindableLayout.SetItemsSource(Patterns, null);
        try
        {
            var data = await Task.Run(() => store.ReadNutritionInsights(source.End, span));
            if (version != insightVersion || report != source) return;
            InsightRange.Text = $"{data.Start:MMM d} – {data.End:MMM d} · {data.Logged} days logged";
            InsightExplanation.Text = data.Eligible == 0
                ? "Set daily targets or Advisor limits and log at least two days with complete values to see patterns."
                : (data.Patterns.Length == 0 ? "No repeated differences in this period. " : "")
                + "Shown when at least two days and half the comparable days fall on the same side of your target. "
                + "Uses logged foods, each day’s targets and current Advisor limits. Missing values are skipped. "
                + "Examples are for comparison only.";
            BindableLayout.SetItemsSource(Patterns, data.Patterns);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidDataException)
        {
            if (version == insightVersion) InsightRange.Text = "Insights unavailable. Reopen to retry.";
        }
    }
    internal event Action<DateOnly>? DiaryRequested;

    internal void SelectNutrient(AdvisorNutrient? nutrient) => selectedNutrient = nutrient;

    internal void ShowLoading(DateOnly end)
    {
        report = null;
        EndDate.Text = $"Through {end:MMM d} ▾";
        SemanticProperties.SetDescription(EndDate, $"Choose last day of nutrient trends, {end:D}");
        Results.IsVisible = false;
        ShowStatus("Loading nutrient trends…");
    }

    internal void ShowLoadError() => ShowStatus("Nutrient trends could not load. Choose a date to try again.");

    internal void ShowReport(NutrientTrendReport loaded)
    {
        report = loaded;
        var nutrients = loaded.Series.Select(series => series.Goal.Nutrient).ToArray();
        int index = Array.IndexOf(nutrients, selectedNutrient);
        updatingPicker = true;
        try
        {
            NutrientPicker.ItemsSource = nutrients.Select(nutrient => nutrient.DisplayName).ToArray();
            NutrientPicker.SelectedIndex = Math.Max(0, index);
        }
        finally
        {
            updatingPicker = false;
        }
        ShowStatus(null);
        Results.IsVisible = true;
        ShowPeriod();
    }

    internal void RefreshChartColors() => Chart.Invalidate();

    private void EndDateClicked(object? sender, EventArgs e) => EndDateRequested?.Invoke(this, EventArgs.Empty);

    private void PeriodClicked(object? sender, EventArgs e)
    {
        int selection = sender == LongPeriod ? NutrientTrendReport.LongPeriod : NutrientTrendReport.ShortPeriod;
        if (selection != period)
            SelectPeriod(selection);
    }

    private void SelectPeriod(int days)
    {
        period = days;
        ShowPeriodButton(ShortPeriod, days == NutrientTrendReport.ShortPeriod);
        ShowPeriodButton(LongPeriod, days == NutrientTrendReport.LongPeriod);
        if (report is not null)
            ShowPeriod();
    }

    private static void ShowPeriodButton(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private void NutrientChanged(object? sender, EventArgs e)
    {
        if (!updatingPicker && report is not null && NutrientPicker.SelectedIndex >= 0)
            ShowNutrient();
    }

    private void ShowPeriod()
    {
        periodSeries = report!.ForPeriod(period);
        if (Insights.IsVisible) ShowInsights(true);
        int loggedDays = periodSeries[0].Days.Count(day => day.Coverage != TrendCoverage.Unlogged);
        BindableLayout.SetItemsSource(Averages, periodSeries.Select(series => new NutrientAverageRow(series, loggedDays)).ToArray());
        EmptyDays.IsVisible = loggedDays == 0;
        scrollToLatest = true;
        ShowNutrient();
    }

    private void ShowNutrient()
    {
        var series = periodSeries[NutrientPicker.SelectedIndex];
        var goal = series.Goal;
        selectedNutrient = goal.Nutrient;
        var first = series.Days[0].Date;
        var last = series.Days[^1].Date;
        string start = first == last ? "" : first.ToString(first.Year == last.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.CurrentCulture) + " – ";
        Range.Text = $"{start}{last:MMM d, yyyy} · {goal.Nutrient.Unit}";
        Reference.Text = goal.Description is string reference ? $"Dashed line · {reference}" : null;
        Reference.IsVisible = Reference.Text is not null;

        var notes = new List<string>(2);
        if (series.Days.Any(day => day.Coverage == TrendCoverage.Partial))
            notes.Add("Outlined bars show known subtotals.");
        if (series.Days.Any(day => day.Coverage == TrendCoverage.Unavailable))
            notes.Add("? marks days with unavailable values.");
        ChartCoverage.Text = string.Join('\n', notes);
        ChartCoverage.IsVisible = notes.Count > 0;

        DayListHeading.Text = $"Logged days · {goal.Nutrient.DisplayName}";
        var rows = series.Days.Select(day => new NutrientTrendDayRow(day, goal.Nutrient)).ToArray();
        BindableLayout.SetItemsSource(DayList, rows.Reverse().Where(row => row.Day.Coverage != TrendCoverage.Unlogged).ToArray());
        drawable.SetNutrition(series.Days);
        drawable.Reference = goal.Reference;
        SetChartDayButtons(rows);
        Chart.Invalidate();
    }

    private void SetChartDayButtons(NutrientTrendDayRow[] rows)
    {
        if (chartButtons.Count != rows.Length)
        {
            foreach (var button in chartButtons)
                PlotDays.Remove(button);
            chartButtons.Clear();
            PlotDays.ColumnDefinitions.Clear();
            Grid.SetColumnSpan(Chart, rows.Length);
            for (int index = 0; index < rows.Length; index++)
            {
                var button = new Button
                {
                    AutomationId = $"NutrientChartDay{index}",
                    BackgroundColor = Colors.Transparent,
                    Padding = 0,
                    MinimumWidthRequest = 0
                };
                button.Clicked += DiaryDayClicked;
                PlotDays.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                PlotDays.Add(button, index, 0);
                chartButtons.Add(button);
            }
        }

        for (int index = 0; index < rows.Length; index++)
        {
            var button = chartButtons[index];
            button.CommandParameter = rows[index];
            SemanticProperties.SetDescription(button, rows[index].OpenDescription);
        }
        ResizePlot();
    }

    private void ResizePlot()
    {
        if (PlotScroll.Width <= 0 || chartButtons.Count == 0)
            return;

        double width = chartButtons.Count <= NutrientTrendReport.ShortPeriod ? PlotScroll.Width
            : Math.Max(PlotScroll.Width, 48 * chartButtons.Count);
        PlotDays.WidthRequest = width;
        SwipeHint.IsVisible = width > PlotScroll.Width;
    }

    private async void PlotSizeChanged(object? sender, EventArgs e)
    {
        ResizePlot();
        if (!scrollToLatest || PlotScroll.Width <= 0 || Math.Abs(PlotDays.Width - PlotDays.WidthRequest) > 1)
            return;

        scrollToLatest = false;
        await PlotScroll.ScrollToAsync(Math.Max(0, PlotDays.Width - PlotScroll.Width), 0, animated: false);
    }

    private void DiaryDayClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: NutrientTrendDayRow row })
            DiaryRequested?.Invoke(row.Day.Date);
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message;
        Status.IsVisible = message is not null;
    }
}
