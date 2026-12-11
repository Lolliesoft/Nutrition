namespace CalorieContext.Mobile;

internal enum HeightUnit { Centimeters, FeetAndInches }
internal enum BodySex { Male, Female }

internal sealed record BodyProfile(double? HeightCm = null, HeightUnit HeightUnit = HeightUnit.Centimeters,
    WeightUnit? WeightUnit = null, BodySex? Sex = null, double? TargetKg = null, double? BaselineKg = null)
{
    internal const double CentimetersPerInch = 2.54;

    internal bool IsValid =>
        (HeightCm is null || HeightCm is double height && double.IsFinite(height) && height > 0)
        && HeightUnit is HeightUnit.Centimeters or HeightUnit.FeetAndInches
        && WeightUnit is null or CalorieContext.Mobile.WeightUnit.Kilograms or CalorieContext.Mobile.WeightUnit.Pounds
        && Sex is null or BodySex.Male or BodySex.Female
        && ValidWeight(TargetKg) && ValidWeight(BaselineKg) && (TargetKg is not null || BaselineKg is null);

    private static bool ValidWeight(double? kg) => kg is null ||
        WeightCheckIn.IsValidAmount(kg.Value, CalorieContext.Mobile.WeightUnit.Kilograms);

    internal static (double Feet, double Inches) SplitHeight(double cm, int digits)
    {
        double total = Math.Round(cm / CentimetersPerInch, digits);
        double feet = Math.Floor(total / 12);
        return (feet, Math.Clamp(total - feet * 12, 0, 12));
    }

    internal string? HeightText
    {
        get
        {
            if (HeightCm is not double cm)
                return null;
            if (HeightUnit == HeightUnit.Centimeters)
                return DiaryTargets.Format(cm, "cm");
            var (feet, inches) = SplitHeight(cm, 2);
            return $"{feet:0} ft {inches:0.##} in";
        }
    }
}

internal sealed record BodyProfileStatus(BodyProfile Settings, WeightCheckIn? Current)
{
    internal WeightUnit Unit => Settings.WeightUnit ?? Current?.Unit ?? WeightUnit.Kilograms;
    internal string? TargetText => Settings.TargetKg is double kg
        ? new WeightCheckIn(default, kg, WeightUnit.Kilograms).Format(Unit) : null;

    internal double? Bmi
    {
        get
        {
            if (Current is null || Settings.HeightCm is not double height)
                return null;
            double metres = height / 100;
            double value = Current.AmountIn(WeightUnit.Kilograms) / (metres * metres);
            return double.IsFinite(value) && value > 0 ? value : null;
        }
    }

    internal double? GoalFraction
    {
        get
        {
            if (Current is null || Settings.TargetKg is not double target || Settings.BaselineKg is not double baseline)
                return null;
            double current = Current.AmountIn(WeightUnit.Kilograms);
            if (Math.Abs(target - baseline) < 0.00001)
                return Math.Abs(current - target) < 0.00001 ? 1 : 0;
            return Math.Clamp((current - baseline) / (target - baseline), 0, 1);
        }
    }
}
