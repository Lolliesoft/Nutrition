using System.Globalization;
using NutritionDiary.Wpf;

internal static class LabReferenceChecks
{
    internal static void Run()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-CA");
            Check("7", "7–35 U/L", LabRangeStatus.InRange);
            Check("35", "7 to 35", LabRangeStatus.InRange);
            Check("6.9", "7–35", LabRangeStatus.BelowRange);
            Check("350", "7–35", LabRangeStatus.AboveRange);
            Check("35", "<35", LabRangeStatus.AboveRange);
            Check("35", "≤ 35", LabRangeStatus.InRange);
            Check("7", "> 7", LabRangeStatus.BelowRange);
            Check("7", "≥7", LabRangeStatus.InRange);
            Check("−1.5", "−2 – −1", LabRangeStatus.InRange);
            Check("1e-3", "0–2e-3 U/L", LabRangeStatus.InRange);
            Check("10", "15–7", LabRangeStatus.Unclassified);
            Check("10", "7–35 kU/L", LabRangeStatus.Unclassified);
            Check("<0.5", "0–1.0", LabRangeStatus.Unclassified);
            Check("Positive", "Negative", LabRangeStatus.Unclassified);
            Check("0.5", "0–1.0", LabRangeStatus.Unclassified, unit: "");
            Check("1,234", "7–3500", LabRangeStatus.Unclassified);
            Check("10", "", LabRangeStatus.ReportedCritical, critical: true);
            Check("10", "7–35", LabRangeStatus.ReportedCritical, critical: true);
            Check("2,75", "2,00–3,25 U/L", LabRangeStatus.InRange, separator: ",");
            Check("2,75", "2,00–3,25 U/L", LabRangeStatus.Unclassified, separator: ".");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            Check("2.75", "2.00–3.25 U/L", LabRangeStatus.InRange, separator: ".");
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
        Console.WriteLine("Lab reference comparisons passed for boundaries, units, decimal conventions, qualified values, and lab critical flags.");
    }

    private static void Check(string result, string range, LabRangeStatus expected, string unit = "U/L",
        bool critical = false, string separator = "")
    {
        var row = new LabResult(0, new DateOnly(2026, 12, 2), "Fixture", result, unit, range)
        {
            ReportedCritical = critical, DecimalSeparator = separator
        };
        var assessment = LabReference.Evaluate(row);
        if (assessment.Status != expected)
            throw new InvalidOperationException($"{result} with range {range} should be {expected}. Found {assessment.Status}.");
    }
}
