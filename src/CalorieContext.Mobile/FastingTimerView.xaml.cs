namespace CalorieContext.Mobile;

public partial class FastingTimerView : ContentView
{
    private FastingPlan? plan;
    private IDispatcherTimer? clock;
    private bool running;
    private DateTimeOffset? runningUntil;
    private DateTimeOffset? startingAt;

    public FastingTimerView() => InitializeComponent();

    internal event EventHandler<bool>? RunningRequested;

    internal void Show(FastingPlan? fasting)
    {
        plan = fasting;
        IsVisible = plan is not null;
        Render();
        if (!IsVisible)
        {
            runningUntil = startingAt = null;
            Pause();
            return;
        }
        if (clock is null)
        {
            clock = Dispatcher.CreateTimer();
            clock.Interval = TimeSpan.FromSeconds(1);
            clock.Tick += (_, _) => Render();
        }
        if (!clock.IsRunning)
            clock.Start();
    }

    internal void Pause() => clock?.Stop();

    internal void SetBusy(bool busy) => ToggleTimer.IsEnabled = !busy;

    private void Render()
    {
        if (plan is null)
            return;
        var now = DateTimeOffset.UtcNow;
        var zone = TimeZoneInfo.Local;
        var access = PremiumAccess.Current;
        var status = plan.ForAccess(access, zone).Check(now, zone);
        if ((runningUntil is { } end && now >= end) || (startingAt is { } start && now >= start))
            _ = FastingReminders.RefreshAsync();
        runningUntil = status.Active?.End;
        startingAt = status.NextStart;
        running = status.Active is not null;
        if (!running && !access.Allows(PremiumFeature.Fasting))
        {
            IsVisible = false;
            Pause();
            return;
        }
        Heading.Text = running ? "Fasting now" : "Fasting";
        TimerText.Text = status.Describe(now, zone);
        ToggleTimer.Text = running ? "Stop" : "Start";
        ToggleTimer.IsVisible = running || !plan.Automatic;
        SemanticProperties.SetDescription(ToggleTimer, running ? "Stop fast" : "Start fast");
        ElapsedProgress.IsVisible = running;
        if (status.Active is { } window)
            ElapsedProgress.Progress = (now - window.Start).TotalSeconds / window.Duration.TotalSeconds;
    }

    private void TimerClicked(object? sender, EventArgs e) => RunningRequested?.Invoke(this, !running);
}
