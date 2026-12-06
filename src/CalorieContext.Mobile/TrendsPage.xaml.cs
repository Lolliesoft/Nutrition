using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record TrendCheckInRow(string Date, string Value);

public partial class TrendsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation mainNavigation;
    private readonly WeekCalorieChart drawable = new();
    private readonly Button[] dayButtons = new Button[DiaryWeek.DaysInWeek];
    private DateOnly end;
    private DateOnly anchor;
    private int loadVersion;
    private bool closing;

    internal TrendsPage(DiaryStore diary, DailyNavigation mainNavigation)
    {
        this.diary = diary;
        this.mainNavigation = mainNavigation;
        anchor = mainNavigation.Day;
        end = DiaryWeek.ClampEnd(anchor);
        InitializeComponent();
        Chart.Drawable = drawable;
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

    private void ThemeChanged(object? sender, AppThemeChangedEventArgs e) => Chart.Invalidate();

    internal Task RefreshSelectedDayAsync()
    {
        var selected = mainNavigation.Day;
        if (selected != anchor)
        {
            anchor = selected;
            end = DiaryWeek.ClampEnd(anchor);
        }
        return LoadWeekAsync(end);
    }

    private async void PreviousClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, -1));
    private async void NextClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, 1));

    private async Task LoadWeekAsync(DateOnly requestedEnd)
    {
        if (closing)
            return;
        int request = ++loadVersion;
        end = requestedEnd;
        var first = DiaryWeek.FirstDay(end);
        var culture = CultureInfo.CurrentCulture;
        WeekRange.Text = first.ToString(first.Year == end.Year ? "MMM d" : "MMM d, yyyy", culture)
            + " – " + end.ToString("MMM d, yyyy", culture);
        PreviousWeek.IsEnabled = end > DiaryWeek.FirstWeekEnd;
        NextWeek.IsEnabled = end < DateOnly.MaxValue;
        CalorieCard.IsVisible = MacroCard.IsVisible = CheckInsCard.IsVisible = WaterCard.IsVisible = false;
        ShowStatus("Loading diary…");

        try
        {
            var week = await Task.Run(() => diary.ReadWeek(requestedEnd));
            if (request == loadVersion)
                ShowWeek(week);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("This week could not load. Reopen Trends to try again.");
        }
    }

    private void ShowWeek(DiaryWeek week)
    {
        LoggedDays.Text = $"{week.LoggedDays} of {DiaryWeek.DaysInWeek} days logged";
        AverageCalories.Text = Nutrition.FormatCalories(week.Calories.Amount);
        CalorieAverageDays.Text = $"Daily average · {Coverage(week.Calories, week.LoggedDays)}";
        CalorieAverage.IsVisible = week.Calories.Amount.HasValue;
        TargetNote.Text = week.CalorieTarget is double target ? $"Dashed line · current target {Nutrition.FormatCalories(target)}" : null;
        TargetNote.IsVisible = TargetNote.Text is not null;

        var notes = new List<string>(2);
        if (week.Days.Any(day => day.CalorieCoverage == TrendCalorieCoverage.Partial))
            notes.Add("Outlined bars show known calories from partial days.");
        if (week.Days.Any(day => day.CalorieCoverage == TrendCalorieCoverage.Unavailable))
            notes.Add("? marks days with unavailable calories.");
        CalorieCoverage.Text = string.Join('\n', notes);
        CalorieCoverage.IsVisible = notes.Count != 0;

        ShowAverage(AverageProtein, ProteinDays, week.Protein, week.LoggedDays);
        ShowAverage(AverageCarbs, CarbDays, week.Carbs, week.LoggedDays);
        ShowAverage(AverageFat, FatDays, week.Fat, week.LoggedDays);
        for (int index = 0; index < dayButtons.Length; index++)
        {
            var day = week.Days[index];
            dayButtons[index].CommandParameter = day.Date;
            var calories = day.Calories;
            string description = day.CalorieCoverage switch
            {
                TrendCalorieCoverage.Unlogged => "No foods logged",
                TrendCalorieCoverage.Unavailable => "Calories unavailable",
                TrendCalorieCoverage.Partial => $"{Nutrition.FormatCalories(calories.Subtotal)} known, {calories.KnownEntries} of {calories.EntryCount} foods",
                _ => $"{Nutrition.FormatCalories(calories.Subtotal)} logged"
            };
            SemanticProperties.SetDescription(dayButtons[index], $"{day.Date:D}. {description}. Open diary.");
        }

        drawable.Week = week;
        CalorieCard.IsVisible = true;
        MacroCard.IsVisible = week.LoggedDays != 0;
        ShowCheckIns(week.CheckIns);
        WaterCard.IsVisible = week.Water.Count > 0;
        if (WaterCard.IsVisible)
        {
            TotalWater.Text = $"{WaterEntry.Format(week.Water.Sum(day => day.Millilitres))} logged";
            BindableLayout.SetItemsSource(WaterRows, week.Water.Select(day =>
                new TrendCheckInRow(FormatCheckInDate(day.Day), WaterEntry.Format(day.Millilitres))).ToArray());
        }
        Chart.Invalidate();
        ShowStatus(week.LoggedDays == 0 ? "No foods logged in these seven days." : null);
    }

    private void ShowCheckIns(WeekCheckIns checkIns)
    {
        bool hasWeight = checkIns.Weights.Count != 0;
        bool hasActivity = checkIns.ActivityDays.Count != 0;
        WeightTrend.IsVisible = hasWeight;
        ActivityTrend.IsVisible = hasActivity;
        CheckInDivider.IsVisible = hasWeight && hasActivity;
        CheckInsCard.IsVisible = hasWeight || hasActivity;
        if (hasWeight)
        {
            var unit = checkIns.Weights[^1].Unit;
            BindableLayout.SetItemsSource(WeightRows, checkIns.Weights.Select(weight =>
                new TrendCheckInRow(FormatCheckInDate(weight.Day), weight.Format(unit))).ToArray());
        }
        if (hasActivity)
        {
            TotalActivity.Text = $"{ActivityCheckIn.FormatMinutes(checkIns.ActivityMinutes)} logged";
            BindableLayout.SetItemsSource(ActivityRows, checkIns.ActivityDays.Select(day =>
                new TrendCheckInRow(FormatCheckInDate(day.Day), ActivityCheckIn.FormatMinutes(day.Minutes))).ToArray());
        }
    }

    private static string FormatCheckInDate(DateOnly date) => date.ToString("ddd, MMM d", CultureInfo.CurrentCulture);

    private static string Coverage(TrendAverage metric, int loggedDays) =>
        $"{metric.Days} of {loggedDays} logged {(loggedDays == 1 ? "day" : "days")}";

    private static void ShowAverage(Label value, Label days, TrendAverage metric, int loggedDays)
    {
        value.Text = Nutrition.FormatGrams(metric.Amount);
        days.Text = Coverage(metric, loggedDays);
    }

    private async void OpenDayClicked(object? sender, EventArgs e)
    {
        if (closing || sender is not Button { CommandParameter: DateOnly selected })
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
