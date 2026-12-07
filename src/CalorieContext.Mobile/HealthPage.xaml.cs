using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record HealthNutrientRow(string Name, string Amount, string Coverage, string? Target)
{
    public bool HasTarget => Target is not null;

    internal static HealthNutrientRow Create(string name, string unit, LoggedNutrient logged,
        NutrientCheckSettings settings = default, bool isMaximum = false)
    {
        string amount = logged.EntryCount > 0 && logged.Subtotal is double total ? $"{total:0.##} {unit}" : "—";
        string coverage = logged.EntryCount == 0 ? "No food entries"
            : $"{logged.KnownEntries:N0} of {logged.EntryCount:N0} with data";
        if (logged.KnownEntries > 0 && !logged.IsComplete)
            coverage += " · known subtotal";
        return new HealthNutrientRow(name, amount, coverage,
            settings is { Enabled: true, Target: double target }
                ? $"Daily {(isMaximum ? "limit" : "target")} {target:0.##} {unit}" : null);
    }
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
        AdvisorButton.IsEnabled = false;
        SummaryCard.IsVisible = HistoryCard.IsVisible = false;
        ShowStatus("Loading health summary…");
        try
        {
            var health = await Task.Run(() => diary.ReadHealthOverview(day));
            if (request != loadVersion)
                return;
            snapshot = health;
            FoodCount.Text = $"{health.FoodCount:N0} {(health.FoodCount == 1 ? "food" : "foods")} logged";
            HealthNutrientRow[] nutrients =
            [
                HealthNutrientRow.Create("Sodium", "mg", health.Sodium, health.Advisor.Sodium),
                HealthNutrientRow.Create("Saturated fat", "g", health.SaturatedFat, health.Advisor.SaturatedFat),
                HealthNutrientRow.Create("Carbohydrates", "g", health.Carbohydrates),
                .. health.KidneyNutrients.Select(check => HealthNutrientRow.Create(check.Nutrient.DisplayName,
                    check.Nutrient.Unit, check.Logged, new NutrientCheckSettings(true, check.Maximum), isMaximum: true))
            ];
            BindableLayout.SetItemsSource(Nutrients, nutrients);
            var first = DiaryWeek.FirstDay(day);
            HistoryRange.Text = first == day ? $"{day:MMM d, yyyy}" : $"{first:MMM d} – {day:MMM d, yyyy}";
            BindableLayout.SetItemsSource(History, health.History);
            EmptyHistory.IsVisible = health.History.Count == 0;
            AdvisorButton.IsEnabled = true;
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

    private async void ProfileClicked(object? sender, EventArgs e) => await OpenAsync(() => new ProfilePage(diary));

    private async void AdvisorClicked(object? sender, EventArgs e)
    {
        if (snapshot is { } health)
            await OpenAsync(() => new HealthAdvisorPage(diary, health.Advisor));
    }

    private async void CheckInsClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new CheckInPage(diary, mainNavigation.Day));

    private async void HistoryDayClicked(object? sender, EventArgs e)
    {
        if (!opening && sender is Button { CommandParameter: HealthHistoryDay day })
            await mainNavigation.OpenDiaryAsync(this, day.Day);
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
