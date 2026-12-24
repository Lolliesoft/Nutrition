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
    private ReviewWeek? weekMode;
    private int loadVersion;
    private bool closing;

    internal TrendsPage(DiaryStore diary, DailyNavigation mainNavigation, AdvisorNutrient? nutrient = null, bool targets = false)
    {
        this.diary = diary;
        this.mainNavigation = mainNavigation;
        anchor = mainNavigation.Day;
        end = DiaryWeek.ClampEnd(anchor);
        InitializeComponent();
        TargetsCalendar.Attach(this, diary, mainNavigation);
        ConnectedWeek.Attach(this, mainNavigation.Connection, diary);
        Nutrients.Store = diary;
        Nutrients.Catalog = mainNavigation.Catalog;
        Nutrients.SelectNutrient(nutrient);
        Nutrients.EndDateRequested += NutrientEndDateRequested;
        Nutrients.DiaryRequested += async day => await OpenDayAsync(day);
        ShowMode(showNutrients: nutrient is not null, targets: targets);
        Chart.Drawable = drawable;
        WeightChart.Drawable = weightPlot;
        WeightChart.HandlerChanged += WeightHandlerChanged;
        WeightChart.HandlerChanging += WeightHandlerChanging;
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
        ConnectedWeek.RefreshColors();
        Nutrients.RefreshChartColors();
    }

    internal Task RefreshSelectedDayAsync()
    {
        var selected = mainNavigation.Day;
        if (selected != anchor)
        {
            anchor = selected;
            TargetsCalendar.ResetSelection();
            end = ReviewPeriod.Week(anchor, weekMode ?? ReviewWeek.Rolling).Last;
        }
        if (TargetsCalendar.IsVisible) return TargetsCalendar.RefreshAsync(selected);
        return Nutrients.IsVisible ? LoadNutrientReportAsync(selected) : LoadWeekAsync(end);
    }

    private async void ModeClicked(object? sender, EventArgs e)
    {
        bool showNutrients = sender == NutrientMode;
        bool targets = sender == TargetsMode;
        if (closing || showNutrients == Nutrients.IsVisible && targets == TargetsCalendar.IsVisible)
            return;
        loadVersion++;
        ShowMode(showNutrients, targets);
        await RefreshSelectedDayAsync();
    }

    private void ShowMode(bool showNutrients, bool targets = false)
    {
        Nutrients.IsVisible = showNutrients;
        TargetsCalendar.IsVisible = targets;
        if (showNutrients || targets) ConnectedWeek.SelectWeek(null);
        OverviewRange.IsVisible = OverviewScroll.IsVisible = !showNutrients && !targets;
        FilterButtons.Select(OverviewMode, OverviewRange.IsVisible);
        FilterButtons.Select(NutrientMode, showNutrients);
        FilterButtons.Select(TargetsMode, targets);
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

    private async void ReportsClicked(object? sender, EventArgs e)
    {
        if (closing || !await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
        closing = true;
        try { await Navigation.PushAsync(new MonthlyNutritionPage(diary, mainNavigation.Catalog, anchor)); }
        finally { closing = false; }
    }

    private async void WeekModeClicked(object? sender, EventArgs e)
    {
        if (closing || weekMode == null) return;
        var choices = ReviewPeriod.Choices;
        const string jump = "Choose a date", today = "Go to current week";
        var selected = await DisplayActionSheetAsync("Progress weeks", "Cancel", null, [today, jump, .. choices]);
        if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
        if (selected == today)
        {
            await LoadWeekAsync(ReviewPeriod.Week(DailyNavigation.Today, weekMode.Value).Last);
            return;
        }
        if (selected == jump)
        {
            closing = true;
            var mode = weekMode.Value;
            try
            {
                // Scope this date to Progress. Returning refreshes this week without
                // changing the Dashboard's logging date or the user's week preference.
                await Navigation.PushAsync(new DiaryCalendarPage(diary, end,
                    date => end = ReviewPeriod.Week(date, mode).Last, CalendarMode.Progress));
            }
            finally { closing = false; }
            return;
        }
        int index = Array.IndexOf(choices, selected);
        if (index < 0 || index == (int)weekMode.Value) return;
        var focus = anchor <= end && anchor >= DiaryWeek.FirstDay(end) ? anchor : end;
        OverviewRange.IsEnabled = false;
        try
        {
            var saved = await Task.Run(() => diary.ChangeOverview(s => s with { Week = (ReviewWeek)index }));
            weekMode = saved.Week;
            await LoadWeekAsync(ReviewPeriod.Week(focus, saved.Week).Last);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        {
            await DisplayAlertAsync("Progress weeks", "Couldn’t save your week preference.", "OK");
        }
        finally { OverviewRange.IsEnabled = true; }
    }

    private async void PreviousClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, -1));
    private async void NextClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, 1));

    private async void HistoryClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { IsEnabled: true } button) return;
        button.IsEnabled = false;
        try { await Navigation.PushAsync(new TargetHistoryPage(diary)); }
        finally { button.IsEnabled = true; }
    }

    private async void CompareClicked(object? sender, EventArgs e)
    {
        if (closing || !OverviewRange.IsVisible) return;
        closing = true;
        try { await Navigation.PushAsync(new PlanComparisonPage(diary, new(DiaryWeek.FirstDay(end), end))); }
        finally { closing = false; }
    }

    private async void ArrangeClicked(object? sender, EventArgs e)
    {
        if (closing) return;
        closing = true;
        try
        {
            var layout = await Task.Run(diary.ReadOverviewSettings);
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PushAsync(new OverviewLayoutPage(diary, layout, health: false));
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        { await DisplayAlertAsync("Progress", "Could not load your layout.", "OK"); }
        finally { closing = false; }
    }

    private void SetProgressCards(OverviewSettings layout, HistoryComparison[] reports)
    {
        // Keep saved workouts beside connected activity without invalidating existing layout preferences.
        View[][] sections = [[CalorieCard], [WorkoutCard, ConnectedWeek], [WeightCard], [ComparisonCard], [MacroCard], [WaterCard]];
        int position = WeeklyCards.Children.IndexOf(PinnedCards);
        foreach (var key in layout.Progress)
        foreach (var section in sections[Array.IndexOf(OverviewSettings.ProgressCards, key)])
        {
            if (WeeklyCards.Children[++position] == section) continue;
            WeeklyCards.Children.Remove(section);
            WeeklyCards.Children.Insert(position, section);
        }
        PinnedCards.Clear();
        foreach (var (pin, report) in layout.Pins.Zip(reports))
        {
            string unit = HistoryComparison.Metrics[pin.Index].Unit;
            var title = new Label { Text = pin.Label + "  ›", FontSize = 17, FontAttributes = FontAttributes.Bold };
            var body = new VerticalStackLayout { Spacing = 5 };
            body.Add(title);
            Label Period(string name, double? avg, HistoryPoint[] readings, string color)
            {
                var value = avg is double n ? DiaryTargets.Format(n, unit) : "—";
                var label = new Label { Text = $"{name}  {value} · {readings.Count(x => x.Value.HasValue)}/{pin.Days} days", FontSize = 14 };
                label.SetDynamicResource(Label.TextColorProperty, color);
                body.Add(label);
                return label;
            }
            var card = new Border { Style = (Style)Resources["TrendCard"], Content = body };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
            {
                if (closing) return;
                closing = true;
                try { await Navigation.PushAsync(new NutritionHistoryPage(diary, end, index: pin.Index, days: pin.Days)); }
                finally { closing = false; }
            };
            card.GestureRecognizers.Add(tap);
            PinnedCards.Add(card);
            var recent = Period("Average", report.CurrentAverage, report.Current, "Accent");
            var prior = Period("Previous", report.PriorAverage, report.Prior, "WaterAccent");
            if (report.Peak > 0)
                body.Add(new GraphicsView { HeightRequest = 62, InputTransparent = true,
                    Drawable = new NutritionHistoryPage.PeriodPlot(report, recent.TextColor, prior.TextColor, report.Peak) });
            SemanticProperties.SetDescription(card, $"{pin.Label}. {recent.Text}. {prior.Text}. Open comparison.");
        }
        PinnedCards.IsVisible = reports.Length > 0;
    }

    private async void ComparePeriodsClicked(object? sender, EventArgs e)
    {
        if (closing) return;
        closing = true;
        try { await Navigation.PushAsync(new NutritionHistoryPage(diary, end)); }
        finally { closing = false; }
    }

    private async void TrainingClicked(object? sender, EventArgs e)
    {
        if (closing) return;
        closing = true;
        try { await Navigation.PushAsync(new TrainingPage(diary, mainNavigation, end)); }
        finally { closing = false; }
    }

    private async void WorkoutInsightsClicked(object? sender, EventArgs e)
    {
        if (closing || !WorkoutCard.IsVisible) return;
        closing = true;
        try { await Navigation.PushAsync(new WorkoutInsightsPage(diary, end, WorkoutMeasure.ActiveCalories)); }
        finally { closing = false; }
    }

    private async void GoalCalendarClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { IsEnabled: true } button) return;
        button.IsEnabled = false;
        try { await Navigation.PushAsync(new GoalCalendarPage(diary, mainNavigation, end)); }
        finally { button.IsEnabled = true; }
    }

    private async void WeeklyReportClicked(object? sender, EventArgs e)
    {
        if (closing || !OverviewRange.IsVisible || !await PremiumAccess.RequireAsync(this, PremiumFeature.Progress))
            return;
        closing = true;
        WeeklyReportButton.IsEnabled = false;
        int request = loadVersion;
        var selectedEnd = end;
        try
        {
            var report = await Task.Run(() => diary.ReadWeeklyReport(selectedEnd));
            if (request == loadVersion)
                await Navigation.PushAsync(new WeeklyReportPage(report, diary, mainNavigation));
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
        if (weekMode == null)
        {
            OverviewRange.IsEnabled = false;
            try
            {
                var mode = await Task.Run(() => diary.ReadOverviewSettings().Week);
                if (request != loadVersion) return;
                weekMode = mode;
                requestedEnd = ReviewPeriod.Week(anchor, mode).Last;
            }
            catch (Exception error) when (error is InvalidDataException or SqliteException or IOException)
            {
                if (request != loadVersion) return;
                weekMode = ReviewWeek.Rolling;
            }
            finally { OverviewRange.IsEnabled = true; }
        }
        end = requestedEnd;
        ConnectedWeek.SelectWeek(end);
        WeekRange.Text = DiaryWeek.FormatRange(end) + "  ▾";
        SemanticProperties.SetDescription(WeekRange, $"{DiaryWeek.FormatRange(end)}, {ReviewPeriod.Choices[(int)weekMode.Value]}. Choose date or week start");
        PreviousWeek.IsEnabled = end > DiaryWeek.FirstWeekEnd;
        NextWeek.IsEnabled = end < DateOnly.MaxValue;
        ComparisonCard.IsVisible = CalorieCard.IsVisible = MacroCard.IsVisible = WeightCard.IsVisible = WaterCard.IsVisible = false;
        PinnedCards.IsVisible = WorkoutCard.IsVisible = false;
        ShowStatus("Loading diary…");

        try
        {
            var (week, body, milestones, workouts, insights) = await Task.Run(() => diary.ReadWeekWithBodyProfile(requestedEnd));
            if (request == loadVersion)
            {
                MilestonePanel.IsVisible = milestones is not null;
                MilestoneHeading.Text = milestones?.Next;
                GoalRemaining.Text = milestones?.Remaining;
                GoalTrend.Text = milestones?.Trend;
                GoalTrend.IsVisible = milestones?.Trend != null;
                GoalOutlook.Text = milestones?.Outlook;
                GoalStepsToggle.IsVisible = milestones?.Steps.Length > 0;
                BindableLayout.SetItemsSource(GoalSteps, milestones?.Steps);
                ShowGoalSteps(false);
                if (workouts != null)
                {
                    WorkoutTotal.Text = workouts.Total;
                    WorkoutSummary.Text = workouts.Summary;
                    WorkoutBreakdown.IsVisible = workouts.Known > 0;
                    WorkoutSources.Text = workouts.Sources;
                    WorkoutCoverage.Text = workouts.Coverage.Length > 0 ? workouts.Coverage :
                        "Daily Health Connect totals are separate and may include these workouts.";
                    WorkoutFood.Show(insights, OpenDayAsync);
                    WorkoutCard.IsVisible = true;
                }
                ShowWeek(week, body);
                var (layout, reports) = await Task.Run(() => diary.ReadPinnedCharts(requestedEnd));
                if (request == loadVersion) SetProgressCards(layout, reports);
            }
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
        TargetNote.Text = week.CalorieTarget is double target ? $"Dashed line · daily target {Nutrition.FormatCalories(target)}"
            : week.ChangingCalories ? "Targets changed this week. Comparisons use the target for each date." : null;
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

        drawable.SetNutrition(chartDays);
        drawable.Reference = week.CalorieTarget;
        drawable.Average = week.Calories.Amount;
        CalorieCard.IsVisible = true;
        var comparisons = TargetComparison.ForWeek(week);
        ComparisonCard.IsVisible = comparisons.Count > 0;
        BindableLayout.SetItemsSource(Comparisons, comparisons);
        MacroCard.IsVisible = week.LoggedDays != 0;
        ShowWeights(week, body);
        WaterCard.IsVisible = week.Water.Count > 0;
        if (WaterCard.IsVisible)
        {
            TotalWater.Text = $"{week.Unit.Format(week.Water.Sum(day => day.Millilitres))} logged";
            BindableLayout.SetItemsSource(WaterRows, week.Water.Select(day =>
                new DatedSummaryRow(day.Day, week.Unit.Format(day.Millilitres))).ToArray());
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
        WeightGoalNote.Text = body.Settings.BaselineKg is double start
            ? $"Start · {new WeightCheckIn(default, start, WeightUnit.Kilograms).Format(body.Unit)}"
            : "Log a weight check-in to track your goal.";
        if (body.Current is { } current)
            WeightGoalNote.Text += $"\nLatest · {current.Format(body.Unit)} on {current.Day:MMM d, yyyy}";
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
        WeightSelection.IsVisible = WeightDelta.IsVisible = weights.Count > 1;
        weightReadings = [];
        activePoint = -1;
        if (weights.Count == 0)
        {
            WeightNote.Text = "No weight check-ins in this range.";
            return;
        }
        var latest = weights[^1];
        var unit = body.Settings.WeightUnit ?? latest.Unit;
        LatestWeight.Text = latest.Format(unit);
        WeightNote.Text = $"{weights.Count} {(weights.Count == 1 ? "check-in" : "check-ins")} · {WeightCheckIn.Symbol(unit)}";
        weightUnit = unit;
        var labels = weights.Select(weight => $"{weight.Day:MMM d} · {weight.AmountIn(unit):0.##}").ToArray();
        FromWeight.ItemsSource = labels;
        ToWeight.ItemsSource = labels;
        weightReadings = weights.Select(weight => new DatedReading(weight.Day, weight.AmountIn(unit))).ToArray();
        weightPlot.Show(week.Days[0].Date, week.Days[^1].Date, weightReadings);
        SelectWeights(0, weights.Count - 1);
        if (weights.Count == 1)
            WeightNote.Text = $"1 check-in · {latest.Day:MMM d} · {latest.Format(unit)}";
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

    private async void OpenDayClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: DateOnly selected })
            await OpenDayAsync(selected);
    }

    private async Task OpenDayAsync(DateOnly selected)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            if (Navigation.NavigationStack.FirstOrDefault() is DiaryPage)
                await mainNavigation.OpenRecapDayAsync(this, selected);
            else await mainNavigation.OpenDiaryAsync(this, selected);
        }
        finally { closing = false; }
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
    }
}
