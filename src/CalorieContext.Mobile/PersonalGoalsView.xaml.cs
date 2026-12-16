namespace CalorieContext.Mobile;

public partial class PersonalGoalsView : ContentView
{
    public PersonalGoalsView() => InitializeComponent();

    public event EventHandler? EditRequested;
    private void EditClicked(object? sender, EventArgs e) => EditRequested?.Invoke(this, e);

    internal void Show(ProfileSettings profile, BodyProfileStatus body)
    {
        About.Text = profile.Goals.Summary;
        About.IsVisible = About.Text.Length > 0;
        IsVisible = About.IsVisible || profile.Goals.UseEstimates || profile.WaterGoal.HasValue;
        var estimate = EnergyEstimate.Calculate(profile.Goals, body, profile.Advisor, out var reason);
        Energy.IsVisible = profile.Goals.UseEstimates;
        Energy.Text = estimate is null ? reason :
            $"Estimated BMR {estimate.Resting:N0} kcal/day\nMaintenance {estimate.Maintenance:N0} kcal/day";
        Water.IsVisible = profile.WaterGoal.HasValue;
        Water.Text = profile.WaterGoal is int amount ? $"Water goal · {profile.Unit.Format(amount)}" : "";
    }
}
