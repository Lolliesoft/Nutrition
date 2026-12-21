using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalorieContext.Core;

// A reply to one Android list. Carry the baseline for each changed row so the phone can
// compare the exact exported week, quantities and prices before accepting any writes.
public sealed record GroceryEdit(GroceryLine Before, GroceryLine After, [property: JsonRequired] bool Purchased)
{
    [JsonIgnore] public bool Valid => Before is { Valid: true } && After is { Valid: true }
        && Before.Name == After.Name && Before.Unit == After.Unit
        && (Before.Amount == After.Amount || Before.Amount != null && After.Amount != null && Before.Unit != "?")
        && (Before != After || Purchased);
    [JsonIgnore] public bool ChangesQuantity => Before.Amount != After.Amount;
    [JsonIgnore] public bool ChangesPacks => Before.Packs != After.Packs;

    public static GroceryLine EditedLine(GroceryLine source, string amount, PackageOptions? packs)
    {
        decimal? quantity = source.Amount;
        if (source.Amount.HasValue)
        {
            if (!decimal.TryParse(amount.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out decimal value)
                || value is < 0.000001m or > GroceryLine.Limit || decimal.Round(value, 6) != value)
                throw new InvalidDataException("Enter a positive quantity up to 100,000,000 with up to six decimals.");
            quantity = value;
        }
        else if (!string.IsNullOrWhiteSpace(amount)) throw new InvalidDataException("Set missing quantities on the phone first.");
        var result = source with { Amount = quantity, Packs = packs };
        if (!result.Valid) throw new InvalidDataException("Review this item’s quantity and package sizes.");
        return result;
    }
}

public sealed record GroceryChanges(int Version, [property: JsonRequired] DateOnly First,
    [property: JsonRequired] DateOnly Last, GroceryEdit[] Edits)
{
    [JsonIgnore] public bool Valid => Version == 1 && Last.DayNumber - First.DayNumber is >= 0 and <= 6
        && Edits is { Length: > 0 and <= 1000 } && Edits.All(e => e is { Valid: true })
        && Edits.Select(e => e.Before.Key).Distinct().Count() == Edits.Length;

    public byte[] Encode()
    {
        if (!Valid) throw InvalidFile();
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(this, GroceryJson.Default.GroceryChanges);
        return data.Length <= GrocerySheet.ByteLimit ? data : throw InvalidFile();
    }

    public static GroceryChanges Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length <= GrocerySheet.ByteLimit)
        {
            try
            {
                if (JsonSerializer.Deserialize(data, GroceryJson.Default.GroceryChanges) is { Valid: true } result) return result;
            }
            catch (JsonException) { }
        }
        throw InvalidFile();
    }

    private static InvalidDataException InvalidFile() =>
        new("Choose a valid Windows grocery changes file (.ccchanges.json, up to 2 MB).");
}
