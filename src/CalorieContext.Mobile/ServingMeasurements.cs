using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum PortionUnit { Servings, Grams }

internal readonly record struct ServingMeasurements(double? GramsPerServing, double? ServingsPerPackage)
{
    internal double? Weight => PositiveAmount(GramsPerServing);
    internal double? PackageCount => PositiveAmount(ServingsPerPackage);
    internal bool HasValues => Weight.HasValue || PackageCount.HasValue;

    internal double? Convert(double amount, PortionUnit from, PortionUnit to)
    {
        if (from == to)
            return PositiveAmount(amount);
        if (Weight is not double grams)
            return null;
        return PositiveAmount(to == PortionUnit.Grams ? amount * grams : amount / grams);
    }

    internal static double? PositiveAmount(double? amount) => EnergyBalance.Known(amount) is > 0 ? amount : null;

    internal static bool TryReadAmount(string? text, double? original, out double? amount) =>
        Nutrition.TryParseOptionalAmount(text, original, out amount) && (amount is null || PositiveAmount(amount) is not null);
}
