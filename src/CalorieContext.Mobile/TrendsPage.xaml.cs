using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class TrendsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation mainNavigation;
    private readonly DailyIntakeChart drawable = new(static amount => amount is > 0 and < 1
        ? "<1" : amount.ToString("0", CultureInfo.CurrentCulture));
    private readonly DatedValueChart weightPlot = new(connect: true);
    private readonly ProgressRing weightGoalPlot = new();
    private readonly Button[] dayButtons = new Button[DiaryWeek.DaysInWeek];
    private DateOnly end;
    private DateOnly anchor;
    private int loadVersion;
    private bool closing;
    private bool showingNutrients;

    internal TrendsPage(DiaryStore diary, DailyNavigation mainNavigation, AdvisorNutrient? nutrient = null)
    {
        this.diary = diary;
        this.mainNavigation = mainNavigation;
        anchor = mainNavigation.Day;
        end = DiaryWeek.ClampEnd(anchor);
        InitializeComponent();
        Nutrients.SelectNutrient(nutrient);
        Nutrients.EndDateRequested += NutrientEndDateRequested;
        Nutrients.DiaryRequested += OpenDayAsync;
        ShowMode(showNutrients: nutrient is not null);
        Chart.Drawable = drawable;
        WeightChart.Drawable = weightPlot;
        WeightGoalPlot.Drawable = weightGoalPlot;
        for (int index = 0; index < dayButtons.Length; index++)
        {
            var button = new Button
            {
                AutomationId = $"TrendDay{index}",
                BackgroundColor = Colors.Transparent,
                Padding = 0,
                MinimumWidthRequest = 0
            };
            button.Clicked += OpenDayClicked;
            dayButtons[index] = button;
            ChartDays.Add(button, index, 0);
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Application.Current is { } app)
            app.RequestedThemeChanged += ThemeChanged;
        await RefreshSelectedDayAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        if (Application.Current is { } app)
            app.RequestedThemeChanged -= ThemeChanged;
        base.OnDisappearing();
    }

    private void ThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        Chart.Invalidate();
        WeightChart.Invalidate();
        Nutrients.RefreshChartColors();
    }

    internal Task RefreshSelectedDayAsync()
    {
        var selected = mainNavigation.Day;
        if (selected != anchor)
        {
            anchor = selected;
            end = DiaryWeek.ClampEnd(anchor);
        }
        return showingNutrients ? LoadNutrientReportAsync(selected) : LoadWeekAsync(end);
    }

    private async void ModeClicked(object? sender, EventArgs e)
    {
        bool showNutrients = sender == NutrientMode;
        if (closing || showNutrients == showingNutrients)
            return;
        ShowMode(showNutrients);
        await RefreshSelectedDayAsync();
    }

    private void ShowMode(bool showNutrients)
    {
        showingNutrients = Nutrients.IsVisible = showNutrients;
        OverviewRange.IsVisible = OverviewScroll.IsVisible = !showNutrients;
        StyleModeButton(OverviewMode, !showNutrients);
        StyleModeButton(NutrientMode, showNutrients);
    }

    private static void StyleModeButton(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private async Task LoadNutrientReportAsync(DateOnly selected)
    {
        int request = ++loadVersion;
        Nutrients.ShowLoading(selected);
        try
        {
            var report = await Task.Run(() => diary.ReadNutrientTrends(selected));
            if (request == loadVersion)
                Nutrients.ShowReport(report);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                Nutrients.ShowLoadError();
        }
    }

    private async void NutrientEndDateRequested(object? sender, EventArgs e)
    {
        if (closing)
            return;
        closing = true;
        try { await Navigation.PushAsync(new DiaryCalendarPage(diary, mainNavigation.Day, mainNavigation.SelectDay)); }
        finally { closing = false; }
    }

    private async void PreviousClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, -1));
    private async void NextClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, 1));

    private async void WeeklyReportClicked(object? sender, EventArgs e)
    {
        if (closing || showingNutrients)
            return;
        closing = true;
        WeeklyReportButton.IsEnabled = false;
        int request = loadVersion;
        var selectedEnd = end;
        try
        {
            var report = await Task.Run(() => diary.ReadWeeklyReport(selectedEnd));
            if (request == loadVersion)
                await Navigation.PushAsync(new WeeklyReportPage(report));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                await DisplayAlertAsync("Weekly report", "This week could not load. Try again.", "OK");
        }
        finally
        {
            closing = false;
            WeeklyReportButton.IsEnabled = true;
        }
    }

    private async Task LoadWeekAsync(DateOnly requestedEnd)
    {
        if (closing)
            return;
        int request = ++loadVersion;
        end = requestedEnd;
        WeekRange.Text = DiaryWeek.FormatRange(end);
        PreviousWeek.IsEnabled = end > DiaryWeek.FirstWeekEnd;
        NextWeek.IsEnabled = end < DateOnly.MaxValue;
        CalorieCard.IsVisible = MacroCard.IsVisible = WeightCard.IsVisible = WaterCard.IsVisible = false;
        ShowStatus("Loading diary…");

        try
        {
            var (week, body) = await Task.Run(() => diary.ReadWeekWithBodyProfile(requestedEnd));
            if (request == loadVersion)
                ShowWeek(week, body);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("This week could not load. Reopen Progress to try again.");
        }
    }

    private void ShowWeek(DiaryWeek week, BodyProfileStatus body)
    {
        var chartDays = week.Days.Select(day => new DailyNutrientTotal(day.Date, day.Calories)).ToArray();
        LoggedDays.Text = $"{week.LoggedDays} of {DiaryWeek.DaysInWeek} days logged";
        AverageCalories.IsVisible = week.Calories.Amount.HasValue;
        AverageCalories.Text = $"{Nutrition.FormatCalories(week.Calories.Amount)} average";
        CalorieAverageDays.Text = week.Calories.Amount.HasValue
            ? $"Dotted line · {week.Calories.Days} complete {(week.Calories.Days == 1 ? "day" : "days")}"
            : "No complete calorie totals to average.";
        TargetNote.Text = week.CalorieTarget is double target ? $"Dashed line · current target {Nutrition.FormatCalories(target)}" : null;
        TargetNote.IsVisible = TargetNote.Text is not null;
        TargetBreakdown.Text = week.CalorieTargetSummary;
        TargetBreakdown.IsVisible = TargetBreakdown.Text is not null;

        var notes = new List<string>(2);
        if (chartDays.Any(day => day.Coverage == TrendCoverage.Partial))
            notes.Add("Outlined bars show known calories from partial days.");
        if (chartDays.Any(day => day.Coverage == TrendCoverage.Unavailable))
            notes.Add("? marks days with unavailable calories.");
        CalorieCoverage.Text = string.Join('\n', notes);
        CalorieCoverage.IsVisible = notes.Count != 0;

        ShowAverage(AverageProtein, ProteinDays, week.Protein, week.LoggedDays);
        ShowAverage(AverageCarbs, CarbDays, week.Carbs, week.LoggedDays);
        ShowAverage(AverageFat, FatDays, week.Fat, week.LoggedDays);
        for (int index = 0; index < dayButtons.Length; index++)
        {
            var day = chartDays[index];
            dayButtons[index].CommandParameter = day.Date;
            var calories = day.Logged;
            string description = day.Coverage switch
            {
                TrendCoverage.Unlogged => "No foods logged",
                TrendCoverage.Unavailable => "Calories unavailable",
                TrendCoverage.Partial => $"{Nutrition.FormatCalories(calories.Subtotal)} known, {calories.KnownEntries} of {calories.EntryCount} foods",
                _ => $"{Nutrition.FormatCalories(calories.Subtotal)} logged"
            };
            SemanticProperties.SetDescription(dayButtons[index], $"{day.Date:D}. {description}. Open diary.");
        }

        drawable.Days = chartDays;
        drawable.Reference = week.CalorieTarget;
        drawable.Average = week.Calories.Amount;
        CalorieCard.IsVisible = true;
        MacroCard.IsVisible = week.LoggedDays != 0;
        ShowWeights(week, body);
        WaterCard.IsVisible = week.Water.Count > 0;
        if (WaterCard.IsVisible)
        {
            TotalWater.Text = $"{WaterEntry.Format(week.Water.Sum(day => day.Millilitres))} logged";
            BindableLayout.SetItemsSource(WaterRows, week.Water.Select(day =>
                new DatedSummaryRow(day.Day, WaterEntry.Format(day.Millilitres))).ToArray());
        }
        Chart.Invalidate();
        ShowStatus(week.LoggedDays == 0 ? "No foods logged in these seven days." : null);
    }

    private void ShowWeights(DiaryWeek week, BodyProfileStatus body)
    {
        WeightGoal.IsVisible = body.TargetText is not null;
        WeightTarget.Text = body.TargetText;
        var goal = body.GoalFraction;
        WeightGoalRing.IsVisible = goal.HasValue;
        WeightGoalNote.Text = body.Current is { } current
            ? $"Latest · {current.Format(body.Unit)}"
            : "Log a weight check-in to track your goal.";
        if (goal is double progress)
        {
            WeightGoalPercent.Text = progress.ToString("P0", CultureInfo.CurrentCulture);
            SemanticProperties.SetDescription(WeightGoalPercent, $"{WeightGoalPercent.Text} toward weight goal");
            weightGoalPlot.Fraction = progress;
            WeightGoalPlot.Invalidate();
        }
        var weights = week.CheckIns.Weights;
        WeightCard.IsVisible = true;
        WeightChart.IsVisible = LatestWeight.IsVisible = weights.Count > 0;
        if (weights.Count == 0)
        {
            WeightNote.Text = "No weight check-ins in this range.";
            return;
        }
        var latest = weights[^1];
        var unit = body.Settings.WeightUnit ?? latest.Unit;
        LatestWeight.Text = latest.Format(unit);
        WeightNote.Text = $"{weights.Count} {(weights.Count == 1 ? "check-in" : "check-ins")} · {WeightCheckIn.Symbol(unit)}";
        weightPlot.Show(week.Days[0].Date, week.Days[^1].Date,
            weights.Select(weight => new DatedReading(weight.Day, weight.AmountIn(unit))).ToArray());
        SemanticProperties.SetDescription(WeightChart, "Weight check-ins. " + string.Join(". ",
            weights.Select(weight => $"{weight.Day:D}, {weight.Format(unit)}")));
        WeightChart.Invalidate();
    }

    private static string Coverage(TrendAverage metric, int loggedDays) =>
        $"{metric.Days} of {loggedDays} logged {(loggedDays == 1 ? "day" : "days")}";

    private static void ShowAverage(Label value, Label days, TrendAverage metric, int loggedDays)
    {
        value.Text = Nutrition.FormatGrams(metric.Amount);
        days.Text = Coverage(metric, loggedDays);
    }

    private void OpenDayClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DateOnly selected })
            OpenDayAsync(selected);
    }

    private async void OpenDayAsync(DateOnly selected)
    {
        if (closing)
            return;
        closing = true;
        try { await mainNavigation.OpenDiaryAsync(this, selected); }
        finally { closing = false; }
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
    }
}
