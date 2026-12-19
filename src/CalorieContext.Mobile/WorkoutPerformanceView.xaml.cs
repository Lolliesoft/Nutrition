namespace CalorieContext.Mobile;

public partial class WorkoutPerformanceView : ContentView
{
    public WorkoutPerformanceView() => InitializeComponent();

    internal void Show(WorkoutPerformance? performance)
    {
        IsVisible = performance?.Weeks.Any(w => w.Sessions > 0 || w.Goals != null) == true;
        if (!IsVisible || performance == null) return;
        Summary.Text = performance.Consistency;
        Change.Text = performance.Comparison;
        BindableLayout.SetItemsSource(Weeks, performance.Weeks);
        Records.Text = performance.Bests.Length > 0 ? string.Join("\n\n", performance.Bests) : "Save a workout to start tracking bests.";
    }

    private void ToggleClicked(object? sender, EventArgs e)
    {
        Breakdown.IsVisible = !Breakdown.IsVisible;
        Toggle.Text = Breakdown.IsVisible ? "Hide" : "Details";
    }
}
