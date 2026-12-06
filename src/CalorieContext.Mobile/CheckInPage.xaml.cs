using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class CheckInPage : ContentPage
{
    private readonly DiaryStore diary;
    private DateOnly day;
    private CheckInDay? snapshot;
    private int loadVersion;
    private bool opening;

    internal CheckInPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        InitializeComponent();
        SelectDay(day);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private void SelectDay(DateOnly selected)
    {
        day = selected;
        DateButton.Text = day.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture) + "  ▾";
        SemanticProperties.SetDescription(DateButton, $"Choose check-in date, {day:D}");
    }

    private async Task RefreshAsync()
    {
        var selected = day;
        int request = ++loadVersion;
        snapshot = null;
        WeightCard.IsVisible = ActivityHeading.IsVisible = false;
        Activities.ItemsSource = null;
        Status.Text = "Loading check-ins…";
        Status.IsVisible = true;
        try
        {
            var checkIns = await Task.Run(() => diary.ReadCheckInDay(selected));
            if (request != loadVersion)
                return;
            snapshot = checkIns;
            var weight = checkIns.Weight;
            WeightValue.Text = weight is null ? "No weight recorded." : weight.Format(weight.Unit);
            WeightValue.FontSize = weight is null ? 14 : 24;
            WeightValue.FontAttributes = weight is null ? FontAttributes.None : FontAttributes.Bold;
            WeightButton.Text = weight is null ? "Record weight" : "Edit weight";
            ActivityTotal.Text = checkIns.Activities.Count == 0
                ? "No activities recorded." : $"{ActivityCheckIn.FormatMinutes(checkIns.ActivityMinutes)} logged";
            Activities.ItemsSource = checkIns.Activities;
            WeightCard.IsVisible = ActivityHeading.IsVisible = true;
            Status.IsVisible = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                Status.Text = "Check-ins could not load. Choose a date to try again.";
        }
    }

    private async void CalendarClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new DiaryCalendarPage(diary, day, SelectDay, CalendarMode.CheckIns));

    private async void WeightClicked(object? sender, EventArgs e)
    {
        if (snapshot is { } checkIns)
            await OpenAsync(() => new CheckInEditorPage(diary, day, checkIns.Weight, checkIns.PreferredUnit));
    }

    private async void AddActivityClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new CheckInEditorPage(diary, day, activity: null));

    private async void EditActivityClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: ActivityCheckIn activity } && activity.Day == day)
            await OpenAsync(() => new CheckInEditorPage(diary, day, activity));
    }

    private async Task OpenAsync(Func<ContentPage> createPage)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(createPage());
        }
        finally
        {
            opening = false;
        }
    }
}
