using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WorkoutHistoryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ConnectedHealth connection;
    private WorkoutPeriod period;
    private int version;
    private bool opening;

    internal WorkoutHistoryPage(DiaryStore diary, ConnectedHealth connection, DateOnly day, int newWorkouts = 0)
    {
        this.diary = diary;
        this.connection = connection;
        period = new(day, false);
        InitializeComponent();
        Discovery.IsVisible = newWorkouts > 0;
        Discovery.Text = newWorkouts == 1 ? "Review 1 new workout · Last 7 days" : $"Review {newWorkouts} new workouts · Last 7 days";
        Review.IsVisible = connection.Provider.Available;
        if (!Review.IsVisible) Grid.SetColumnSpan(CheckIn, 2);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        Discovery.IsVisible = false;
        version++;
        base.OnDisappearing();
    }

    private async void PeriodClicked(object? sender, EventArgs e)
    {
        if (period.Monthly == (sender == Month)) return;
        period = period with { Monthly = sender == Month };
        await LoadAsync();
    }

    private async void StepClicked(object? sender, EventArgs e)
    {
        period = period.Shift(sender == Earlier ? -1 : 1);
        await LoadAsync();
    }

    private async void TodayClicked(object? sender, EventArgs e)
    {
        period = period with { Anchor = DailyNavigation.Today };
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var request = ++version;
        var range = period;
        Dates.Text = range.Label;
        Earlier.IsEnabled = range.Start > DateOnly.MinValue;
        Later.IsEnabled = range.End < DailyNavigation.Today;
        Reset.IsVisible = range.Anchor != DailyNavigation.Today;
        SetTab(Week, !range.Monthly);
        SetTab(Month, range.Monthly);
        GoalCard.IsVisible = Chart.IsVisible = Performance.IsVisible = false;
        Sessions.ItemsSource = null;
        Note.Text = "Loading activities…";
        try
        {
            var result = await Task.Run(() => diary.ReadWorkoutHistory(range.Start, range.End));
            var comparison = range.Monthly ? null : await Task.Run(() => diary.ReadWorkoutPerformance(range.End));
            if (request != version) return;
            Performance.Show(comparison);
            var goals = comparison?.Current.Goals;
            if (goals != null)
            {
                BindableLayout.SetItemsSource(Goals, goals.Progress(result).ToArray());
                GoalCard.IsVisible = true;
            }
            Total.Text = result.Summary;
            BindableLayout.SetItemsSource(Bars, result.Breakdown());
            Chart.IsVisible = result.Entries.Length > 0;
            Note.Text = Chart.IsVisible ? "Tap an activity for details and its check-ins."
                : Review.IsVisible ? "No activities saved for this period. Log one in Check-ins or review workouts from Health Connect."
                : "No activities saved for this period. Log an activity in Check-ins.";
            Sessions.ItemsSource = result.Entries;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            if (request == version) Note.Text = "Couldn’t load activities. Try another period.";
        }
    }

    private static void SetTab(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private async void DetailsClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: WorkoutEntry row } || opening) return;
        if (await DisplayAlertAsync(row.Name, row.Description, "Open check-ins", "Close"))
            await OpenAsync(new CheckInPage(diary, row.Activity.Day));
    }

    private async void CheckInsClicked(object? sender, EventArgs e) =>
        await OpenAsync(new CheckInPage(diary, period.Anchor));

    private async void GoalsClicked(object? sender, EventArgs e)
    {
        try
        {
            var history = await Task.Run(() => diary.ReadActivityHistory());
            period = period with { Monthly = false };
            await OpenAsync(new ActivityGoalsPage(diary, history, period.End));
        }
        catch (Exception error) when (error is InvalidDataException or SqliteException)
        {
            await DisplayAlertAsync("Weekly goals", "Couldn’t load goals. Please try again.", "OK");
        }
    }

    private async void InsightsClicked(object? sender, EventArgs e) =>
        await OpenAsync(new WorkoutInsightsPage(diary, period.Anchor));

    private async void NewClicked(object? sender, EventArgs e) =>
        await OpenAsync(new WorkoutPage(diary, connection, DailyNavigation.Today, 7));

    private async void ReviewClicked(object? sender, EventArgs e)
    {
        var today = DailyNavigation.Today;
        await OpenAsync(new WorkoutPage(diary, connection,
            HealthConnectSummary.InRange(period.Anchor, today) ? period.Anchor : today));
    }

    private async Task OpenAsync(ContentPage page)
    {
        if (opening || Navigation.NavigationStack.LastOrDefault() != this) return;
        if (page is WorkoutPage && !await PremiumAccess.RequireAsync(this, PremiumFeature.Health)) return;
        if (page is WorkoutInsightsPage && !await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
        opening = true;
        try { await Navigation.PushAsync(page); }
        finally { opening = false; }
    }
}
