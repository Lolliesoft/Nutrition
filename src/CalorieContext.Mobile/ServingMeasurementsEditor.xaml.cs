using System.Globalization;

namespace CalorieContext.Mobile;

public partial class ServingMeasurementsEditor : ContentView
{
    private ServingMeasurements original;

    public ServingMeasurementsEditor() => InitializeComponent();

    internal Entry[] VisibleFields => IsVisible ? [ServingWeight, PackageCount] : [];
    internal Entry? InvalidField { get; private set; }

    internal bool HasInput => !string.IsNullOrWhiteSpace(ServingWeight.Text) || !string.IsNullOrWhiteSpace(PackageCount.Text);

    internal void Load(ServingMeasurements? measurements, string prefix)
    {
        original = measurements.GetValueOrDefault();
        ServingWeight.AutomationId = $"{prefix}GramsPerServing";
        PackageCount.AutomationId = $"{prefix}ServingsPerPackage";
        SetAmount(ServingWeight, original.Weight);
        SetAmount(PackageCount, original.PackageCount);
    }

    internal bool WeightWouldChange(ServingMeasurements scanned) => scanned.Weight is double proposal
        && ServingMeasurements.TryReadAmount(ServingWeight.Text, original.Weight, out var weight)
        && weight is double entered && entered != proposal;

    internal void ApplyScan(ServingMeasurements scanned, bool replaceBasis)
    {
        if (scanned.Weight is not null || replaceBasis)
            SetAmount(ServingWeight, scanned.Weight);
        if (scanned.PackageCount is not null || replaceBasis)
            SetAmount(PackageCount, scanned.PackageCount);
    }

    internal bool TryRead(out ServingMeasurements? measurements, out string? error)
    {
        measurements = null;
        InvalidField = null;
        if (!ServingMeasurements.TryReadAmount(ServingWeight.Text, original.Weight, out var grams))
        {
            InvalidField = ServingWeight;
            error = "Enter grams per serving greater than zero, or leave the field blank.";
            return false;
        }
        if (!ServingMeasurements.TryReadAmount(PackageCount.Text, original.PackageCount, out var count))
        {
            InvalidField = PackageCount;
            error = "Enter servings per package greater than zero, or leave the field blank.";
            return false;
        }

        error = null;
        if (grams.HasValue || count.HasValue)
            measurements = new(grams, count);
        return true;
    }

    private static void SetAmount(Entry field, double? amount)
    {
        string? text = amount?.ToString(CultureInfo.CurrentCulture);
        field.MaxLength = Math.Max(field.MaxLength, text?.Length ?? 0);
        field.Text = text;
    }
}
