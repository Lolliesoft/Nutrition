using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ActivityPage : ContentPage
{
    private readonly DiaryStore diary;
    private DateOnly end;
    private int loadVersion;
    private bool opening;

    internal ActivityPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        end = DiaryWeek.ClampEnd(day);
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadWeekAsync(end);
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private async void PreviousClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, -1));
    private async void NextClicked(object? sender, EventArgs e) => await LoadWeekAsync(DiaryWeek.Shift(end, 1));

    private async Task LoadWeekAsync(DateOnly requestedEnd)
    {
        end = requestedEnd;
        int request = ++loadVersion;
        WeekRange.Text = DiaryWeek.FormatRange(end);
        PreviousWeek.IsEnabled = end > DiaryWeek.FirstWeekEnd;
        NextWeek.IsEnabled = end < DateOnly.MaxValue;
        Details.IsVisible = false;
        Status.Text = "Loading check-ins…";
        Status.IsVisible = true;
        try
        {
            var (checkIns, workouts) = await Task.Run(() => (diary.ReadWeekCheckIns(requestedEnd),
                diary.ReadWorkoutHistory(DiaryWeek.FirstDay(requestedEnd), requestedEnd).Entries));
            if (request != loadVersion)
                return;

            ActivityTotal.Text = workouts.Length == 0 ? "No activity logged in this range." : ActivityCalories.Summary(workouts);
            BindableLayout.SetItemsSource(ActivityRows, workouts.GroupBy(w => w.Activity.Day).OrderBy(g => g.Key)
                .Select(g => new DatedSummaryRow(g.Key, ActivityCalories.Summary(g.ToArray()))).ToArray());
            EmptyWeights.IsVisible = checkIns.Weights.Count == 0;
            var unit = checkIns.Weights.LastOrDefault()?.Unit ?? WeightUnit.Kilograms;
            BindableLayout.SetItemsSource(WeightRows, checkIns.Weights.Select(weight =>
                new DatedSummaryRow(weight.Day, weight.Format(unit))).ToArray());
            Details.IsVisible = true;
            Status.IsVisible = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                Status.Text = "This week could not load. Choose another range to try again.";
        }
    }

    private async void CheckInsClicked(object? sender, EventArgs e)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(new CheckInPage(diary, end)); }
        finally { opening = false; }
    }
}
