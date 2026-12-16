using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record HealthNutrientRow(NutrientGoal Goal, LoggedNutrient Logged)
{
    public bool HasTrend => Goal.Nutrient != AdvisorNutrient.MealCarbs;
    public string Name => HasTrend ? Goal.Nutrient.DisplayName : "Carbohydrates";
    public string Amount => Logged.EntryCount > 0 && Logged.Subtotal is double total
        ? DiaryTargets.Format(total, Goal.Nutrient.Unit) : "—";
    public string? Target => Goal.Description;
    public bool HasTarget => Target is not null;

    public string Coverage
    {
        get
        {
            if (Logged.EntryCount == 0)
                return "No food entries";
            string coverage = $"{Logged.KnownEntries:N0} of {Logged.EntryCount:N0} {(Logged.EntryCount == 1 ? "food" : "foods")} with data";
            return Logged.KnownEntries > 0 && !Logged.IsComplete ? $"Known subtotal · {coverage}" : coverage;
        }
    }

    public string TrendDescription =>
        $"{Name}. {Amount}. {Coverage}. {(HasTarget ? $"{Target}. " : "")}Open {Name.ToLowerInvariant()} trends.";
}

public partial class HealthPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation mainNavigation;
    private HealthOverview? snapshot;
    private int loadVersion;
    private bool opening;

    internal HealthPage(DiaryStore diary, DailyNavigation mainNavigation)
    {
        this.diary = diary;
        this.mainNavigation = mainNavigation;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshSelectedDayAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    internal async Task RefreshSelectedDayAsync()
    {
        var day = mainNavigation.Day;
        DateButton.Text = $"{day:ddd, MMM d, yyyy}  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose health date, {day:D}");
        int request = ++loadVersion;
        snapshot = null;
        AdvisorButton.IsEnabled = Contributors.IsEnabled = false;
        SourceNote.Text = null;
        SummaryCard.IsVisible = HistoryCard.IsVisible = BiometricCard.IsVisible = false;
        ShowStatus("Loading health summary…");
        try
        {
            var health = await Task.Run(() => diary.ReadHealthOverview(day));
            if (request != loadVersion)
                return;
            snapshot = health;
            if (health.Biometrics is { } bio)
            {
                Readings.Clear();
                foreach (var metric in bio.Pins)
                    Readings.Add(BiometricRow.Create(bio, metric, () => OpenAsync(() =>
                        new BiometricTrendPage(diary, day, metric))));
                BiometricCard.IsVisible = true;
            }
            FoodCount.Text = $"{health.FoodCount:N0} {(health.FoodCount == 1 ? "food" : "foods")} logged";
            var nutrients = health.Nutrients.Select(item => new HealthNutrientRow(item.Goal, item.Logged)).ToArray();
            BindableLayout.SetItemsSource(Nutrients, nutrients);
            var first = DiaryWeek.FirstDay(day);
            HistoryRange.Text = first == day ? $"{day:MMM d, yyyy}" : $"{first:MMM d} – {day:MMM d, yyyy}";
            BindableLayout.SetItemsSource(History, health.History);
            EmptyHistory.IsVisible = health.History.Count == 0;
            AdvisorButton.IsEnabled = true;
            Contributors.IsEnabled = health.FoodCount > 0;
            SourceNote.Text = Contributors.IsEnabled
                ? "See which portions contributed most and which foods lack data."
                : "Log food on this date to see its contributions.";
            SummaryCard.IsVisible = HistoryCard.IsVisible = true;
            ShowStatus(null);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("The health summary could not load. Choose a date to try again.");
        }
    }

    private async void DateClicked(object? sender, EventArgs e) => await OpenAsync(() =>
        new DiaryCalendarPage(diary, mainNavigation.Day, mainNavigation.SelectDay, CalendarMode.Health));

    private async void AddReadingClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new BiometricEditorPage(diary, mainNavigation.Day));

    private async void AllClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new MeasurementsPage(diary, mainNavigation.Day));

    private async void ProfileClicked(object? sender, EventArgs e) => await OpenAsync(() => new ProfilePage(diary));

    private async void ScheduleClicked(object? sender, EventArgs e) => await OpenAsync(() => new HealthSchedulePage(diary));

    private async void HealthRecordsClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new HealthRecordsPage(diary, mainNavigation.Day));

    private async void AdvisorClicked(object? sender, EventArgs e)
    {
        if (snapshot is { } health)
            await OpenAsync(() => new HealthAdvisorPage(diary, health.Advisor));
    }

    private async void SourcesClicked(object? sender, EventArgs e)
    {
        if (snapshot is { FoodCount: > 0 } health) await OpenAsync(() => new NutrientSourcesPage(health));
    }

    private async void CheckInsClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new CheckInPage(diary, mainNavigation.Day));

    private async void HistoryDayClicked(object? sender, EventArgs e)
    {
        if (!opening && sender is Button { CommandParameter: HealthHistoryDay day })
            await mainNavigation.OpenDiaryAsync(this, day.Day);
    }

    private async void NutrientClicked(object? sender, EventArgs e)
    {
        if (!opening && sender is Button { CommandParameter: HealthNutrientRow { HasTrend: true } row })
            await mainNavigation.OpenNutrientTrendsAsync(this, row.Goal.Nutrient);
    }

    private async Task OpenAsync(Func<ContentPage> createPage)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(createPage()); }
        finally { opening = false; }
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message;
        Status.IsVisible = message is not null;
    }
}
