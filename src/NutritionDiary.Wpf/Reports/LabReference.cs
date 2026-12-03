using System.Globalization;
using System.Text.RegularExpressions;

namespace NutritionDiary.Wpf;

internal enum LabRangeStatus { Unclassified, InRange, BelowRange, AboveRange, ReportedCritical }

internal readonly record struct LabLimit(double Value, bool Inclusive);

internal readonly record struct LabBounds(LabLimit? Lower, LabLimit? Upper);

internal readonly record struct LabEvaluation(double? Number, LabBounds? Bounds, LabRangeStatus Status);

internal static class LabReference
{
    private const string NumberPattern = @"[+-]?(?:[0-9]+(?:[.,][0-9]*)?|[.,][0-9]+)(?:[eE][+-]?[0-9]+)?";
    private static readonly Regex Interval = new(@"\A(?<lower>" + NumberPattern + @")\s*(?:[-–—]|\bto\b)\s*(?<upper>" + NumberPattern + @")\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex OneSided = new(@"\A(?<operator><=|>=|<|>|≤|≥)\s*(?<value>" + NumberPattern + @")\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static LabEvaluation Evaluate(LabResult result)
    {
        var format = CultureInfo.CurrentCulture.NumberFormat;
        if (result.DecimalSeparator.Length > 0 && result.DecimalSeparator != format.NumberDecimalSeparator)
        {
            format = (NumberFormatInfo)format.Clone();
            format.NumberDecimalSeparator = result.DecimalSeparator;
        }

        double? number = Number(result.Result, format);
        string unit = result.Unit.Trim();
        LabBounds? bounds = unit.Length == 0 ? null : ReadBounds(result.ReferenceRange, unit, format);
        var status = LabRangeStatus.Unclassified;
        if (result.ReportedCritical) status = LabRangeStatus.ReportedCritical;
        else if (number is double value && bounds is LabBounds limits)
        {
            status = limits.Lower is LabLimit lower && (value < lower.Value || value == lower.Value && !lower.Inclusive)
                ? LabRangeStatus.BelowRange
                : limits.Upper is LabLimit upper && (value > upper.Value || value == upper.Value && !upper.Inclusive)
                    ? LabRangeStatus.AboveRange : LabRangeStatus.InRange;
        }
        return new(number, bounds, status);
    }

    internal static string Label(LabRangeStatus status) => status switch
    {
        LabRangeStatus.InRange => "In range",
        LabRangeStatus.BelowRange => "Below range",
        LabRangeStatus.AboveRange => "Above range",
        LabRangeStatus.ReportedCritical => "Lab-marked critical",
        _ => "Not classified"
    };

    private static LabBounds? ReadBounds(string raw, string unit, NumberFormatInfo format)
    {
        string text = raw.Trim().Replace('−', '-');
        return ParseBounds(text, format) ?? (text.EndsWith(unit, StringComparison.Ordinal)
            ? ParseBounds(text[..^unit.Length].TrimEnd(), format) : null);
    }

    private static LabBounds? ParseBounds(string text, NumberFormatInfo format)
    {
        var pair = Interval.Match(text);
        if (pair.Success)
        {
            double? low = Number(pair.Groups["lower"].Value, format), high = Number(pair.Groups["upper"].Value, format);
            return low is double min && high is double max && min <= max ? new(new(min, true), new(max, true)) : null;
        }

        var cutoff = OneSided.Match(text);
        if (!cutoff.Success || Number(cutoff.Groups["value"].Value, format) is not double value) return null;
        return cutoff.Groups["operator"].Value switch
        {
            "<" => new(null, new(value, false)),
            "<=" or "≤" => new(null, new(value, true)),
            ">" => new(new(value, false), null),
            _ => new(new(value, true), null)
        };
    }

    private static double? Number(string text, NumberFormatInfo format) =>
        double.TryParse(text.Replace('−', '-'), NumberStyles.Float, format, out double number) && double.IsFinite(number) ? number : null;
}
