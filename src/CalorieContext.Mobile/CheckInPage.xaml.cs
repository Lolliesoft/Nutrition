using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class CheckInPage : ContentPage
{
    private readonly DiaryStore diary;
    private DateOnly day;
    private CheckInDay? snapshot;
    private string? reusedWorkout;
    private int loadVersion;
    private bool opening;

    internal CheckInPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        InitializeComponent();
        var display = DeviceDisplay.Current.MainDisplayInfo;
        ArrangeHeadings(display.Width / display.Density);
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

    protected override void OnSizeAllocated(double width, double height)
    {
        ArrangeHeadings(width);
        base.OnSizeAllocated(width, height);
    }

    // Choose the rows before the CollectionView measures its header. Moving a button
    // from the inner Grid's SizeChanged leaves Android with the old header height.
    private void ArrangeHeadings(double width)
    {
        if (width <= 0 || WeightHeading == null || ActivityHeading == null) return;
        var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
        double available = width - 40; // page padding
        ArrangeAction(WeightHeading, WeightButton, available - WeightCard.Padding.HorizontalThickness - 2 < 288 * scale);
        ArrangeAction(ActivityHeading, AddActivityButton, available < 288 * scale);
    }

    private static void ArrangeAction(Grid row, Button action, bool stack)
    {
        if (Grid.GetRow(action) == (stack ? 1 : 0)) return;
        Grid.SetColumnSpan((View)row.Children[0], stack ? 2 : 1);
        Grid.SetRow(action, stack ? 1 : 0);
        Grid.SetColumn(action, stack ? 0 : 1);
        Grid.SetColumnSpan(action, stack ? 2 : 1);
        row.RowSpacing = stack ? 8 : 0;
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
            ActivityTotal.Text = ActivityCalories.Summary(checkIns.Workouts);
            Activities.ItemsSource = checkIns.Workouts;
            WeightCard.IsVisible = ActivityHeading.IsVisible = true;
            Status.IsVisible = false;
            if (reusedWorkout is { } key)
            {
                reusedWorkout = null;
                var saved = checkIns.Workouts.FirstOrDefault(w => w.Key == key);
                Status.Text = saved == null ? "This workout is no longer available."
                    : $"{saved.Name} is already in your diary. No duplicate added.";
                Status.IsVisible = true;
                SemanticScreenReader.Default.Announce(Status.Text);
                if (saved != null)
                    Dispatcher.Dispatch(() =>
                    {
                        if (request == loadVersion) Activities.ScrollTo(saved, position: ScrollToPosition.MakeVisible);
                    });
            }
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

    private async void AddActivityClicked(object? sender, EventArgs e)
    {
        if (snapshot is { } checkIns)
            await OpenAsync(() => new CheckInEditorPage(diary, day, checkIns, null, key => reusedWorkout = key),
                PremiumFeature.Activity);
    }

    private async void EditActivityClicked(object? sender, EventArgs e)
    {
        if (snapshot is { } checkIns && sender is Button { CommandParameter: WorkoutEntry workout } &&
            workout.Activity.Day == day && checkIns.Workouts.Contains(workout))
            await OpenAsync(() => new CheckInEditorPage(diary, day, checkIns, workout), PremiumFeature.Activity);
    }

    private async Task OpenAsync(Func<ContentPage> createPage, PremiumFeature access = PremiumFeature.Diary)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            if (await PremiumAccess.RequireAsync(this, access))
                await Navigation.PushAsync(createPage());
        }
        finally
        {
            opening = false;
        }
    }
}
