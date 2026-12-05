using System.Text.RegularExpressions;

namespace CalorieContext.Core;

public static class GlobalTradeItemNumber
{
    public static string? Normalize(string? value)
    {
        var digits = Regex.Replace(value ?? "", @"[\s-]", "");
        if (digits.Length is not (8 or 12 or 13 or 14) || digits.Any(c => c is < '0' or > '9') || digits.All(c => c == '0'))
            return null;

        int sum = 0;
        for (int index = digits.Length - 2, weight = 3; index >= 0; index--, weight = 4 - weight)
            sum += (digits[index] - '0') * weight;
        return (10 - sum % 10) % 10 == digits[^1] - '0' ? digits.PadLeft(14, '0') : null;
    }
}
