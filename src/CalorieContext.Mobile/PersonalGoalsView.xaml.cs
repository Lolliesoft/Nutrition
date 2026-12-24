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
        var regular = EnergyEstimate.Calculate(profile.Goals, body, profile.Advisor, out var reason);
        var estimate = regular ?? (profile.Goals.UseEstimates ? TargetAdjustments.DisplayEstimate(profile, body) : null);
        Energy.IsVisible = estimate is not null;
        Unavailable.IsVisible = profile.Goals.UseEstimates && regular is null;
        Unavailable.Text = estimate is not null && regular is null
            ? $"{reason} Maintenance is shown for reference. Your weight goal stays the same."
            : reason;
        if (estimate is not null)
        {
            Bmr.Show(ProfileMetric.Bmr(estimate));
            Maintenance.Show(ProfileMetric.Maintenance(estimate));
        }
        Water.IsVisible = profile.WaterGoal.HasValue;
        Water.Text = profile.WaterGoal is int amount ? $"Water goal · {profile.Unit.Format(amount)}" : "";
    }
}
