using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public sealed record GroceryPack([property: JsonRequired] decimal Size, decimal? Price)
{
    internal bool Valid => Size is >= 0.001m and <= 1000000m && decimal.Round(Size, 3) == Size &&
        (Price == null || Price is >= 0 and <= 1000000m && decimal.Round(Price.Value, 2) == Price);
}

public sealed record PackageOptions(GroceryPack First, GroceryPack? Second = null)
{
    [JsonIgnore] public bool Valid => First is { Valid: true } &&
        (Second == null || Second.Valid && Second.Size != First.Size && Second.Price.HasValue == First.Price.HasValue);

    public static PackageOptions? Parse(string? size, string? price, string? otherSize, string? otherPrice)
    {
        static decimal ParseNumber(string text) =>
            decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var n) ? n : -1;
        static GroceryPack? Read(string? amount, string? cost) =>
            string.IsNullOrWhiteSpace(amount) && string.IsNullOrWhiteSpace(cost) ? null :
            new(ParseNumber(amount ?? ""), string.IsNullOrWhiteSpace(cost) ? null : ParseNumber(cost));
        var first = Read(size, price);
        var second = Read(otherSize, otherPrice);
        if (first == null && second == null) return null;
        if (first == null || new PackageOptions(first, second) is not { Valid: true } result)
            throw new InvalidDataException("Use different positive pack sizes (up to 3 decimals). Enter a price for each size (up to 2 decimals) or leave all prices blank.");
        return result;
    }

    // For a fixed number of large packs, buying more than the minimum number
    // of smaller packs can never lower cost, surplus or pack count.
    public GroceryPurchase? Cover(decimal? amount)
    {
        if (!Valid || amount is not > 0 or > GroceryLine.Limit) return null;
        var large = First;
        var small = Second;
        if (small != null && small.Size > large.Size) (large, small) = (small, large);
        decimal need = amount.Value;
        decimal max = decimal.Ceiling(need / large.Size);
        if (small == null) return new(large, max, null, 0);
        if (max > 10000) return null;
        GroceryPurchase? best = null;
        for (int n = 0; n <= (int)max; n++)
        {
            decimal m = Math.Max(0, decimal.Ceiling((need - n * large.Size) / small.Size));
            var candidate = new GroceryPurchase(large, n, small, m);
            if (best == null || candidate.Rank.CompareTo(best.Rank) < 0) best = candidate;
        }
        return best;
    }
}

public sealed record GroceryPurchase(GroceryPack Large, decimal Count, GroceryPack? Small, decimal Others)
{
    public decimal Amount => Count * Large.Size + Others * (Small?.Size ?? 0);
    public decimal? Cost => Count * Large.Price + Others * (Small?.Price ?? 0);
    internal (decimal Cost, decimal Amount, decimal Packs) Rank => (Cost ?? 0, Amount, Count + Others);
    public string Describe(string unit) => string.Join(" + ", new[] {
        Count > 0 ? $"{Count:0} × {Large.Size:0.###} {unit}" : null,
        Others > 0 ? $"{Others:0} × {Small!.Size:0.###} {unit}" : null }.OfType<string>());
}

public sealed record GroceryLine(string Name, string Unit, decimal? Amount, PackageOptions? Packs = null)
{
    public const decimal Limit = 100000000m;
    public static decimal? Quantity(double? amount) => amount is >= 0.000001 and <= (double)Limit ?
        decimal.Ceiling((decimal)amount * 1000000m) / 1000000m : null;
    private static bool Text(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 400 &&
        text.Trim() == text && !text.Any(char.IsControl);
    [JsonIgnore] public bool Valid => Text(Name) && Text(Unit) && (Amount == null ||
        Amount is >= 0.000001m and <= Limit && decimal.Round(Amount.Value, 6) == Amount) && Packs is not { Valid: false };
    [JsonIgnore] public (string Name, string Unit) Key => (Name.ToUpperInvariant(), Unit.ToUpperInvariant());
    [JsonIgnore] public string Need => Amount == null ? "Review amount" : $"{Amount:0.######} {Unit}";
    [JsonIgnore] public string Summary => $"{Name} · {Need}";
    [JsonIgnore] public GroceryPurchase? Purchase => Packs?.Cover(Amount);
    [JsonIgnore] public string Recommendation => Amount == null ? "Check the quantity before estimating." :
        Packs == null ? "Enter a package size to estimate." : Purchase is not { } p ? "Review large quantity." :
        $"{p.Describe(Unit)} · {(p.Cost is decimal price ? price.ToString("C2") : "No price")}\n" +
        $"Buy {p.Amount:0.###} {Unit} · {p.Amount - Amount:0.######} {Unit} extra";

    public static GroceryLine[] Group(IEnumerable<GroceryLine> lines) => lines.GroupBy(l => l.Key).Select(group =>
    {
        decimal? amount = group.Any(l => l.Amount == null) ? null : group.Sum(l => l.Amount);
        return group.First() with { Amount = amount > Limit ? null : amount };
    }).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
}

public sealed record GrocerySheet(int Version, [property: JsonRequired] DateOnly First,
    [property: JsonRequired] DateOnly Last, GroceryLine[] Lines)
{
    public const int ByteLimit = 2000000;
    [JsonIgnore] public bool Valid => Version == 1 && Last.DayNumber - First.DayNumber is >= 0 and <= 6 &&
        Lines is { Length: <= 1000 } && Lines.All(l => l is { Valid: true }) &&
        Lines.Select(l => l.Key).Distinct().Count() == Lines.Length;
    [JsonIgnore] public string Estimate
    {
        get
        {
            var known = Lines.Select(l => l.Purchase?.Cost).OfType<decimal>().ToArray();
            string amount = known.Length == 0 ? "No prices yet" : known.Sum().ToString("C2");
            return $"{amount} · {known.Length} of {Lines.Length} priced";
        }
    }

    public byte[] Encode()
    {
        if (!Valid) throw new InvalidDataException("Review item names, quantities and week before sharing.");
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(this, GroceryJson.Default.GrocerySheet);
        if (json.Length > ByteLimit) throw InvalidSheet();
        return json;
    }

    public static GrocerySheet Decode(byte[] json)
    {
        if (json.Length <= ByteLimit)
        {
            try
            {
                if (JsonSerializer.Deserialize(json, GroceryJson.Default.GrocerySheet) is { Valid: true } result) return result;
            }
            catch (JsonException) { }
        }
        throw InvalidSheet();
    }

    private static InvalidDataException InvalidSheet() => new("Choose a valid CalorieContext shopping file (up to 2 MB).");
}

[JsonSerializable(typeof(GrocerySheet))]
[JsonSerializable(typeof(GroceryChanges))]
[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
internal partial class GroceryJson : JsonSerializerContext;
