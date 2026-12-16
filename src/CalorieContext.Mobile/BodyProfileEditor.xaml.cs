using System.Globalization;

namespace CalorieContext.Mobile;

public partial class BodyProfileEditor : ContentView
{
    private BodyProfileStatus original = null!;
    private WeightUnit weightUnit;
    private HeightUnit heightUnit;
    private BodySex? sex;
    private WeightCheckIn? initial, target;
    private double? heightCm;
    private bool heightEdited;
    private bool guided;
    private const string HeightError = "Enter a positive height, or leave it blank. Use whole feet and fewer than 12 inches.";
    private const string WeightError = "Enter positive weights, or leave them blank.";

    internal event EventHandler? Edited;
    internal event EventHandler<string>? ValidationFailed;

    public BodyProfileEditor()
    {
        InitializeComponent();
        foreach (var input in new[] { InitialWeight, Target, Feet, Inches, Centimeters })
            input.TextChanged += (_, _) =>
            {
                if (input != InitialWeight && input != Target) heightEdited = true;
                Edited?.Invoke(this, EventArgs.Empty);
            };
    }

    internal void Load(BodyProfileStatus saved, BodyProfileEdit? draft = null)
    {
        original = saved;
        var settings = draft?.Settings ?? saved.Settings;
        initial = draft?.FirstWeight;
        target = settings.TargetKg is double kg ? new(default, kg, WeightUnit.Kilograms) : null;
        weightUnit = settings.WeightUnit ?? saved.Unit;
        heightUnit = settings.HeightUnit;
        heightCm = settings.HeightCm;
        sex = settings.Sex;
        InitialWeightFields.IsVisible = saved.Current is null;
        CurrentWeightFields.IsVisible = saved.Current is not null;
        WeightDate.Text = saved.Current?.Day.ToString("d");
        ShowWeights();
        ShowHeight();
        ShowSex();
    }

    // Reuse the same values, conversion precision and validation on separate wizard steps.
    internal void SplitForSetup(ContentView about, ContentView goal)
    {
        guided = true;
        BodyFields.Remove(SexFields);
        about.Content = SexFields;
        WeightFields.Remove(TargetFields);
        Grid.SetColumn(TargetFields, 0);
        goal.Content = TargetFields;
        Grid.SetColumnSpan(InitialWeightFields, 2);
        Grid.SetColumnSpan(CurrentWeightFields, 2);
        ProfileKeyboard.SetOrder(Target);
    }

    internal void ResetMeasurements()
    {
        var keepSex = sex;
        var keepTarget = target;
        Load(original);
        sex = keepSex;
        target = keepTarget;
        ShowSex();
        ShowWeights();
    }

    internal void DiscardInvalidGoal()
    {
        if (!ReadWeight(Target.Text, ref target)) Target.Text = FormatWeight(target);
    }

    private static void Select(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }

    private void SexClicked(object? sender, EventArgs e)
    {
        sex = sender == Male ? BodySex.Male : sender == Female ? BodySex.Female : null;
        ShowSex();
    }

    private void ShowSex()
    {
        Select(Unset, sex is null);
        Select(Male, sex == BodySex.Male);
        Select(Female, sex == BodySex.Female);
    }

    private void WeightUnitClicked(object? sender, EventArgs e)
    {
        var next = sender == Pounds ? WeightUnit.Pounds : WeightUnit.Kilograms;
        if (weightUnit == next) return;
        if (!ReadWeights())
        {
            ValidationFailed?.Invoke(this, WeightError);
            return;
        }
        weightUnit = next;
        ShowWeights();
    }

    private void ShowWeights()
    {
        Select(Pounds, weightUnit == WeightUnit.Pounds);
        Select(Kilograms, weightUnit == WeightUnit.Kilograms);
        string unit = WeightCheckIn.Symbol(weightUnit);
        InitialUnit.Text = TargetUnit.Text = unit;
        SemanticProperties.SetDescription(InitialWeight, $"Starting weight in {unit}");
        SemanticProperties.SetDescription(Target, $"Target weight in {unit}");
        InitialWeight.Text = FormatWeight(initial);
        Target.Text = FormatWeight(target);
        CurrentWeight.Text = original.Current?.Format(weightUnit);
    }

    private string? FormatWeight(WeightCheckIn? weight) =>
        weight?.AmountIn(weightUnit).ToString("0.#####", CultureInfo.CurrentCulture);

    // A unit switch must not replace a stored measurement with its rounded display value.
    private bool ReadWeights() => ReadWeight(InitialWeight.Text, ref initial) && ReadWeight(Target.Text, ref target);

    private bool ReadWeight(string? text, ref WeightCheckIn? originalWeight)
    {
        if (text == FormatWeight(originalWeight)) return true;
        if (!DiaryTargets.TryParseOptional(text, null, out var weight) ||
            weight is double value && !WeightCheckIn.IsValidAmount(value, weightUnit))
            return false;
        originalWeight = weight is double amount ? new(default, amount, weightUnit) : null;
        return true;
    }

    private void HeightUnitClicked(object? sender, EventArgs e)
    {
        var next = sender == Imperial ? HeightUnit.FeetAndInches : HeightUnit.Centimeters;
        if (heightUnit == next) return;
        if (!ReadHeight())
        {
            ValidationFailed?.Invoke(this, HeightError);
            return;
        }
        bool focused = Feet.IsFocused || Inches.IsFocused || Centimeters.IsFocused;
        heightUnit = next;
        ShowHeight();
        if (focused) Dispatcher.Dispatch(() => (ImperialHeight.IsVisible ? Feet : Centimeters).Focus());
    }

    private bool ReadHeight()
    {
        if (!heightEdited) return true;
        bool valid = heightUnit == HeightUnit.Centimeters
            ? DiaryTargets.TryParseOptional(Centimeters.Text, null, out heightCm)
            : BodyProfile.TryHeight(Feet.Text, Inches.Text, out heightCm);
        if (valid) heightEdited = false;
        return valid;
    }

    private void ShowHeight()
    {
        MetricHeight.IsVisible = heightUnit == HeightUnit.Centimeters;
        ImperialHeight.IsVisible = !MetricHeight.IsVisible;
        Select(Imperial, ImperialHeight.IsVisible);
        Select(Metric, MetricHeight.IsVisible);
        Centimeters.Text = heightCm?.ToString("0.#####", CultureInfo.CurrentCulture);
        if (heightCm is double height)
        {
            var (feet, inches) = BodyProfile.SplitHeight(height, 5);
            Feet.Text = feet.ToString("0", CultureInfo.CurrentCulture);
            Inches.Text = inches.ToString("0.#####", CultureInfo.CurrentCulture);
        }
        else Feet.Text = Inches.Text = null;
        heightEdited = false;
        if (guided && MetricHeight.IsVisible) ProfileKeyboard.SetOrder(InitialWeight, Centimeters);
        else if (guided) ProfileKeyboard.SetOrder(InitialWeight, Feet, Inches);
        else if (MetricHeight.IsVisible) ProfileKeyboard.SetOrder(InitialWeight, Target, Centimeters);
        else ProfileKeyboard.SetOrder(InitialWeight, Target, Feet, Inches);
    }

    internal bool TryRead(out BodyProfileEdit edit, out string error)
    {
        edit = null!;
        if (!ReadHeight()) { error = HeightError; return false; }
        if (!ReadWeights()) { error = WeightError; return false; }

        WeightCheckIn? first = original.Current is null && initial is not null
            ? new(DateOnly.FromDateTime(DateTime.Today), initial.AmountIn(weightUnit), weightUnit) : null;
        double? goal = target?.AmountIn(WeightUnit.Kilograms);
        var settings = original.Settings with { HeightCm = heightCm, HeightUnit = heightUnit, Sex = sex,
            TargetKg = goal, BaselineKg = goal is null ? null : original.Settings.BaselineKg };
        if (settings != original.Settings || first is not null || weightUnit != original.Unit)
            settings = settings with { WeightUnit = weightUnit };
        edit = new(original.Settings, settings, first);
        error = "";
        return true;
    }
}
