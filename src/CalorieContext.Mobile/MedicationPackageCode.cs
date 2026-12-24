using System.Text.RegularExpressions;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum PackageCodeKind { Barcode, Din, Npn, Ndc, CanadianNumber }
internal sealed record MedicationPackageMatch(string Name, string Source, string Identifier, string? Details = null);
internal sealed record MedicationLookupResult(MedicationPackageMatch[] Matches, bool Incomplete);

// A printed product number and the retail barcode are independent identifiers.
// Never infer a drug or country from the first digits of a UPC.
internal sealed record MedicationPackageCode(PackageCodeKind Kind, string Value)
{
    private static readonly Regex Printed = new(
        @"\b(DIN|NPN|NDC)\b[\s:#.№-]*(?<number>[0-9]+(?:[ \t]*-[ \t]*[0-9]+){0,2})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static MedicationPackageCode? Barcode(string? input) =>
        input is { Length: <= 48 } && GlobalTradeItemNumber.Normalize(input) is string gtin
            ? new(PackageCodeKind.Barcode, gtin) : null;

    internal static string RetailDigits(string gtin) => gtin.Length != 14 ? gtin
        : gtin.StartsWith("000000", StringComparison.Ordinal) ? gtin[6..]
        : gtin.StartsWith("00", StringComparison.Ordinal) ? gtin[2..] : gtin[0] == '0' ? gtin[1..] : gtin;

    internal static MedicationPackageCode? Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 64) return null;
        string text = Normalize(input.Trim());
        string? prefix = null;
        if (text.Length >= 3 && text[..3] is "DIN" or "NPN" or "NDC")
        {
            prefix = text[..3];
            text = text[3..].TrimStart(' ', ':', '#', '.', '№', '-');
        }
        string number = text.Replace(" ", "").Replace("\t", "");
        if (number.Length == 0 || number.Any(c => !char.IsAsciiDigit(c) && c != '-') ||
            !number.Any(c => c is >= '1' and <= '9')) return null;
        if (prefix is "DIN" or "NPN" || prefix == null && number.Length == 8 && !number.Contains('-'))
        {
            if (number.Length != 8 || number.Contains('-')) return null;
            return new(prefix == "DIN" ? PackageCodeKind.Din : prefix == "NPN"
                ? PackageCodeKind.Npn : PackageCodeKind.CanadianNumber, number);
        }
        if (number.Contains('-'))
        {
            var parts = number.Split('-');
            if (parts.Length == 3 && (parts[0].Length, parts[1].Length, parts[2].Length) is
                (4, 4, 2) or (5, 3, 2) or (5, 4, 1) or (5, 4, 2) or (6, 4, 2))
                return new(PackageCodeKind.Ndc, number);
        }
        else if (number.Length is 10 or 11 || prefix == "NDC" && number.Length == 12)
            return new(PackageCodeKind.Ndc, number);
        return prefix == null ? Barcode(number) : null;
    }

    // Only consider explicitly labelled identifiers in camera text. Amounts,
    // telephone numbers, dates and lot numbers must never trigger a search.
    internal static MedicationPackageCode[] FromLabel(string text)
    {
        string normalized = Normalize(text[..Math.Min(text.Length, 16384)]);
        return Printed.Matches(normalized).Cast<Match>()
            .Where(m => m.Index + m.Length == normalized.Length ||
                !char.IsAsciiLetterOrDigit(normalized[m.Index + m.Length]))
            .Select(m => Parse(m.Groups[1].Value + " " + m.Groups["number"].Value))
            .OfType<MedicationPackageCode>().Distinct().Take(6).ToArray();
    }

    private static string Normalize(string text) => text.ToUpperInvariant().Replace('–', '-')
        .Replace('‑', '-').Replace('−', '-').Replace('—', '-');
}
