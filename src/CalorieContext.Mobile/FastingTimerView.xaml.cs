namespace CalorieContext.Mobile;

public partial class FastingTimerView : ContentView
{
    private FastingPlan? plan;
    private IDispatcherTimer? clock;
    private bool running;

    public FastingTimerView() => InitializeComponent();

    internal event EventHandler<bool>? RunningRequested;

    internal void Show(FastingPlan? fasting)
    {
        plan = fasting;
        IsVisible = plan is not null;
        Render();
        if (plan is null)
        {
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
        var status = plan.Check(now, zone);
        running = status.Active is not null;
        TimerText.Text = status.Describe(now, zone);
        ToggleTimer.Text = running ? "Stop" : "Start";
        SemanticProperties.SetDescription(ToggleTimer, running ? "Stop fast" : "Start fast");
        ElapsedProgress.IsVisible = running;
        if (status.Active is { } window)
            ElapsedProgress.Progress = (now - window.Start).TotalSeconds / window.Duration.TotalSeconds;
    }

    private void TimerClicked(object? sender, EventArgs e) => RunningRequested?.Invoke(this, !running);
}
