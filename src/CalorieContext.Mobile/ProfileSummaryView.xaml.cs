namespace CalorieContext.Mobile;

public partial class ProfileSummaryView : ContentView
{
    public ProfileSummaryView() => InitializeComponent();

    public event EventHandler? EditTargets;
    public event EventHandler? EditAdvisor;

    internal void Show(ProfileSettings profile, bool reviewing = false)
    {
        TargetSource.IsVisible = profile.Goals.Method.HasValue || profile.Split.HasValue;
        UpdateMode.Text = profile.Mode.Label();
        TargetSource.Text = profile.Split is { } ratio ? ratio.Summary : reviewing ? $"Selected plan · {profile.Goals.Method}" : $"Last setup · {profile.Goals.Method}";
        CaloriesValue.Text = TargetText(profile.Targets.Calories, "kcal");
        ProteinValue.Text = TargetText(profile.Targets.Protein, "g");
        CarbsValue.Text = TargetText(profile.Targets.Carbs, "g");
        FatValue.Text = TargetText(profile.Targets.Fat, "g");
        SodiumValue.Text = CheckText(profile.Advisor.Sodium, "mg");
        SaturatedFatValue.Text = CheckText(profile.Advisor.SaturatedFat, "g");
        MealCarbsValue.Text = CheckText(profile.Advisor.MealCarbs, "g per meal or snack");
        KidneyValue.Text = profile.Advisor.Kidney.Enabled ? "On" : "Off";
        LabelChecksValue.Text = profile.Advisor.Labels.Enabled ? "On" : "Off";
    }

    private static string TargetText(double? value, string unit) =>
        value is double known ? DiaryTargets.Format(known, unit) : "Not set";

    private static string CheckText(NutrientCheckSettings settings, string unit)
    {
        if (!settings.Enabled)
            return "Off";
        return settings.Target is double target ? $"On · {DiaryTargets.Format(target, unit)}" : "On";
    }

    private void EditTargetsClicked(object? sender, EventArgs e) => EditTargets?.Invoke(this, EventArgs.Empty);

    private void EditHealthAdvisorClicked(object? sender, EventArgs e) => EditAdvisor?.Invoke(this, EventArgs.Empty);
}
