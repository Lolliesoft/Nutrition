using System.Globalization;

namespace CalorieContext.Mobile;

public partial class HealthAdvisorEditor : ContentView
{
    private HealthAdvisorSettings loaded;
    private bool onlyEnabledTargets;

    public HealthAdvisorEditor()
    {
        InitializeComponent();
        SodiumSwitch.Toggled += (_, _) => ChecksChanged();
        SaturatedFatSwitch.Toggled += (_, _) => ChecksChanged();
        MealCarbsSwitch.Toggled += (_, _) => ChecksChanged();
        foreach (var target in new[] { SodiumTarget, SaturatedFatTarget, MealCarbTarget })
            target.TextChanged += (_, _) => Edited?.Invoke(this, EventArgs.Empty);
    }

    internal event EventHandler? Edited;

    internal void Load(HealthAdvisorSettings settings, bool showOnlyEnabledTargets = false)
    {
        loaded = settings;
        onlyEnabledTargets = showOnlyEnabledTargets;
        SodiumSwitch.IsToggled = settings.Sodium.Enabled;
        SodiumTarget.Text = settings.Sodium.Target?.ToString(CultureInfo.CurrentCulture);
        SaturatedFatSwitch.IsToggled = settings.SaturatedFat.Enabled;
        SaturatedFatTarget.Text = settings.SaturatedFat.Target?.ToString(CultureInfo.CurrentCulture);
        MealCarbsSwitch.IsToggled = settings.MealCarbs.Enabled;
        MealCarbTarget.Text = settings.MealCarbs.Target?.ToString(CultureInfo.CurrentCulture);
        ShowTargetFields();
    }

    internal bool TryRead(out HealthAdvisorSettings settings, out string error)
    {
        settings = default;
        if (!TryReadTarget(SodiumTarget, SodiumSwitch.IsToggled, loaded.Sodium.Target, out var sodiumTarget))
        {
            error = "Enter a sodium target greater than zero, or leave it blank.";
            return false;
        }
        if (!TryReadTarget(SaturatedFatTarget, SaturatedFatSwitch.IsToggled, loaded.SaturatedFat.Target, out var saturatedFatTarget))
        {
            error = "Enter a saturated fat target greater than zero, or leave it blank.";
            return false;
        }
        if (!TryReadTarget(MealCarbTarget, MealCarbsSwitch.IsToggled, loaded.MealCarbs.Target, out var mealCarbTarget))
        {
            error = "Enter a carb target per meal or snack greater than zero, or leave it blank.";
            return false;
        }

        settings = loaded with
        {
            Sodium = new(SodiumSwitch.IsToggled, sodiumTarget),
            SaturatedFat = new(SaturatedFatSwitch.IsToggled, saturatedFatTarget),
            MealCarbs = new(MealCarbsSwitch.IsToggled, mealCarbTarget)
        };
        error = "";
        return true;
    }

    private bool TryReadTarget(Entry input, bool enabled, double? saved, out double? target)
    {
        if (!onlyEnabledTargets || enabled)
            return DiaryTargets.TryParseOptional(input.Text, saved, out target);

        target = saved;
        return true;
    }

    private void ChecksChanged()
    {
        ShowTargetFields();
        Edited?.Invoke(this, EventArgs.Empty);
    }

    private void ShowTargetFields()
    {
        SodiumTargetField.IsVisible = !onlyEnabledTargets || SodiumSwitch.IsToggled;
        SaturatedFatTargetField.IsVisible = !onlyEnabledTargets || SaturatedFatSwitch.IsToggled;
        MealCarbTargetField.IsVisible = !onlyEnabledTargets || MealCarbsSwitch.IsToggled;
        ProfileKeyboard.SetOrder([.. new[] { SodiumTarget, SaturatedFatTarget, MealCarbTarget }
            .Where(entry => entry.Parent is VisualElement { IsVisible: true })]);
    }
}
