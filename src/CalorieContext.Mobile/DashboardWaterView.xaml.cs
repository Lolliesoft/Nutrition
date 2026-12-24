namespace CalorieContext.Mobile;

public partial class DashboardWaterView : ContentView
{
    public DashboardWaterView() => InitializeComponent();

    public event EventHandler? Requested;
    private void WaterClicked(object? sender, EventArgs e) => Requested?.Invoke(this, e);

    internal void Show(WaterDay? day)
    {
        WaterButton.IsEnabled = day is not null;
        WaterTotal.Text = day is { } water
            ? water.Goal is int goal ? $"{water.Unit.DisplayNumber(water.Millilitres)} / {water.Unit.Format(goal)}"
                : $"{water.Unit.Format(water.Millilitres)} · No goal"
            : "Water";
        WaterMeter.IsVisible = day?.Goal is > 0;
        if (day is { Goal: > 0 } waterWithGoal)
            WaterMeter.Progress = Math.Clamp((double)waterWithGoal.Millilitres / waterWithGoal.Goal.Value, 0, 1);
        SemanticProperties.SetDescription(WaterButton, day is null ? "Log water" : $"Log water, {WaterTotal.Text}");
    }
}
