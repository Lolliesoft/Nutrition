using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class FastingPage : ContentPage
{
    private readonly DiaryStore diary;
    private bool busy;

    internal static async Task OpenAsync(Page owner, DiaryStore diary)
    {
        // An existing schedule can always be inspected and removed. Do not force
        // someone through an offer to stop a timer that was already running.
        if (!PremiumAccess.Allows(PremiumFeature.Fasting))
        {
            try
            {
                var schedule = await Task.Run(diary.ReadFastingPlan);
                if (owner.Navigation.NavigationStack.LastOrDefault() != owner) return;
                if (schedule is null && !await PremiumAccess.RequireAsync(owner, PremiumFeature.Fasting)) return;
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                await owner.DisplayAlertAsync("Intermittent fasting", "The fasting schedule could not load.", "OK");
                return;
            }
        }
        await owner.Navigation.PushAsync(new FastingPage(diary));
    }

    private FastingPage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
        Timer.RunningRequested += TimerRequested;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) window.Resumed += OnResume;
        UpdateAccess();
        try { ShowPlan(diary.ReadFastingPlan()); }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowNotice("The fasting schedule could not load.");
        }
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= OnResume;
        Timer.Pause();
        base.OnDisappearing();
    }

    private void OnResume(object? sender, EventArgs e) => UpdateAccess();

    private void UpdateAccess()
    {
        var allowed = PremiumAccess.Allows(PremiumFeature.Fasting);
        StartDay.IsEnabled = StartTime.IsEnabled = EndTime.IsEnabled = allowed;
        Automatic.IsEnabled = RepeatDaily.IsEnabled = allowed;
        PausedNotice.IsVisible = !allowed;
        SaveSchedule.Text = allowed ? "Save schedule" : "View Premium";
    }

    private void ShowPlan(FastingPlan? plan)
    {
        StartTime.Time = plan?.Start.ToTimeSpan();
        EndTime.Time = plan?.End.ToTimeSpan();
        Automatic.IsToggled = plan?.Automatic ?? true;
        RepeatDaily.IsToggled = plan?.RepeatDaily ?? true;
        StartDay.Date = plan?.StartDay?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        RemoveSchedule.IsVisible = plan is not null;
        Timer.Show(plan);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy || !await PremiumAccess.RequireAsync(this, PremiumFeature.Fasting))
            return;
        if (StartTime.Time is not TimeSpan start || EndTime.Time is not TimeSpan end || start == end)
        {
            ShowNotice("Choose two different times.");
            return;
        }
        if (StartDay.Date is not DateTime date || DateOnly.FromDateTime(date) == DateOnly.MaxValue)
        {
            ShowNotice("Choose the date you want the fast to begin.");
            return;
        }

        var startTime = TimeOnly.FromTimeSpan(start);
        var endTime = TimeOnly.FromTimeSpan(end);
        bool auto = Automatic.IsToggled;
        bool repeat = RepeatDaily.IsToggled;
        await UpdateAsync(() => diary.SaveFastingSchedule(startTime, endTime, auto, DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(date), repeat),
            plan =>
            {
                ShowPlan(plan);
                ShowNotice("Schedule saved.");
            });
    }

    private async void TimerRequested(object? sender, bool running)
    {
        if (busy || (running && !await PremiumAccess.RequireAsync(this, PremiumFeature.Fasting))) return;
        await UpdateAsync(() => diary.SetFastingRunning(running, DateTimeOffset.UtcNow, TimeZoneInfo.Local), Timer.Show, running);
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        if (await DisplayAlertAsync("Remove fasting schedule?", "This also clears the current timer from Today.", "Remove", "Cancel"))
            await UpdateAsync(() =>
            {
                diary.RemoveFastingSchedule();
                return null;
            }, plan =>
            {
                ShowPlan(plan);
                ShowNotice("Schedule removed.");
            });
    }

    private async Task UpdateAsync(Func<FastingPlan?> change, Action<FastingPlan?> show, bool startedManually = false)
    {
        if (busy)
            return;
        busy = true;
        SaveSchedule.IsEnabled = RemoveSchedule.IsEnabled = false;
        Timer.SetBusy(true);
        Notice.IsVisible = false;
        try
        {
            var plan = await Task.Run(change);
            await FastingReminders.RefreshAsync(startedManually ? plan?.Manual?.Start : null);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                show(plan);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowNotice("The fasting timer could not be updated. Try again.");
        }
        finally
        {
            busy = false;
            SaveSchedule.IsEnabled = RemoveSchedule.IsEnabled = true;
            Timer.SetBusy(false);
        }
    }

    private void ShowNotice(string text)
    {
        Notice.Text = text;
        Notice.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
