namespace NutritionDiary.Wpf;

internal sealed record LabResult(long Id, DateOnly Date, string Test, string Result, string Unit, string ReferenceRange)
{
    public string Source { get; init; } = "";
    public bool ReportedCritical { get; init; }
    internal string DecimalSeparator { get; init; } = "";
    public string RangeLabel => LabReference.Label(LabReference.Evaluate(this).Status);
}
