using CalorieContext.Core;
using System.Security.Cryptography;
using System.Text;

namespace CalorieContext.Mobile;

internal enum PantryLocation { Cupboard, Fridge, Freezer, Other }
internal enum PantryFilter { All, Low, Dated }

internal sealed record PantryItem(string Id, string Name, double Amount, string Unit, PantryLocation Location,
    double? LowAt = null, DateOnly? BestBefore = null, string? Barcode = null)
{
    internal bool IsValid => (Guid.TryParseExact(Id, "N", out _) ||
            (Id.Length == 64 && Id.All(char.IsAsciiHexDigitUpper)))
        && !string.IsNullOrWhiteSpace(Name) && !Name.Any(char.IsControl)
        && !string.IsNullOrWhiteSpace(Unit) && !Unit.Any(char.IsControl)
        && (Barcode == null || GlobalTradeItemNumber.Normalize(Barcode) == Barcode)
        && Enum.IsDefined(Location) && Amount >= 0 && double.IsFinite(Amount)
        && (LowAt is null || LowAt >= 0 && double.IsFinite(LowAt.Value));

    internal bool IsLow => Amount <= (LowAt ?? 0);
    internal bool IsDated(DateOnly today) =>
        Amount > 0 && BestBefore is { } date && date.DayNumber - today.DayNumber <= 7;

    internal string Display(double value) => value == 0
        ? Unit == "each" ? "0" : $"0 {Unit}" : new ShoppingQuantity(value, Unit).Display;

    internal string? Notice(DateOnly today)
    {
        if (Amount == 0)
            return "Out of stock";
        var notes = new List<string>();
        if (IsLow)
            notes.Add("Low stock");
        if (BestBefore is { } date)
            notes.Add(date == today ? "Best before today" : date < today
                ? $"Past date · {date:MMM d, yyyy}" : $"Best before {date:MMM d, yyyy}");
        return notes.Count == 0 ? null : string.Join("  ·  ", notes);
    }

    internal PantryItem? ChangeAmount(double amount, bool add)
    {
        if (ServingMeasurements.PositiveAmount(amount) is null || (!add && amount > Amount))
            return null;
        // Keep user-entered decimal portions exact across repeated uses, e.g. 0.3 L minus 0.1 L.
        double result = Amount is >= 1e-12 and <= 1e15 && amount is >= 1e-12 and <= 1e15
            ? (double)((decimal)Amount + (add ? (decimal)amount : -(decimal)amount))
            : add ? Amount + amount : Amount - amount;
        if (!double.IsFinite(result) || result == Amount)
            return null;
        return this with { Amount = result };
    }

    // One batch per shopping row per week. Unlike row positions, this survives a plan refresh.
    internal static string ShoppingId(MealPlanWeek week, ShoppingItem item)
    {
        var identity = item.Identity;
        string key = FormattableString.Invariant($"{week.First.DayNumber}/{week.Last.DayNumber}/{identity.Food.Length}/{identity.Food}");
        if (!item.IsManual)
            key += FormattableString.Invariant($"/{identity.Unit?.Length ?? 0}/{identity.Unit}/{identity.Review}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    internal static PantryItem FromShopping(MealPlanWeek week, ShoppingItem item) =>
        new(ShoppingId(week, item), item.Name, item.Quantity?.Amount ?? 0, item.Quantity?.Unit ?? "each", PantryLocation.Cupboard);
}

internal sealed class PantryInventory
{
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Name, string Unit), double> amounts = [];

    internal PantryInventory(IEnumerable<PantryItem> items)
    {
        foreach (var item in items)
        {
            ids.Add(item.Id);
            var (key, scale) = Measure(item.Name, item.Unit);
            amounts[key] = amounts.GetValueOrDefault(key) + item.Amount * scale;
        }
    }

    internal bool Stocked(MealPlanWeek week, ShoppingItem item) => ids.Contains(PantryItem.ShoppingId(week, item));

    internal ShoppingQuantity? OnHand(ShoppingItem item)
    {
        if (item.Quantity is not { } quantity)
            return null;
        var (key, scale) = Measure(item.Name, quantity.Unit);
        return ServingMeasurements.PositiveAmount(amounts.GetValueOrDefault(key) / scale) is double amount
            ? new(amount, quantity.Unit) : null;
    }

    internal static ((string Name, string Unit) Key, double Scale) Measure(string name, string unit)
    {
        string label = name.Trim().ToUpperInvariant();
        string normalized = unit.Trim().ToUpperInvariant();
        return normalized switch
        {
            "G" or "GRAM" or "GRAMS" => ((label, "G"), 1),
            "KG" or "KILOGRAM" or "KILOGRAMS" => ((label, "G"), 1000),
            "ML" or "MILLILITER" or "MILLILITERS" or "MILLILITRE" or "MILLILITRES" => ((label, "ML"), 1),
            "L" or "LITER" or "LITERS" or "LITRE" or "LITRES" => ((label, "ML"), 1000),
            _ => ((label, normalized), 1)
        };
    }
}
