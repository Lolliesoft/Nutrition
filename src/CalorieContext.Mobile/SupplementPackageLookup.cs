using System.Globalization;
using System.Text.Json;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

// The NIH DSLD search endpoint matches any text on the label. Only the
// individual label response exposes the UPC field needed for a confirmed hit.
internal static class SupplementPackageLookup
{
    private const string Api = "https://api.ods.od.nih.gov/dsld/v9/";

    internal static async Task<MedicationPackageMatch[]> FindAsync(HttpClient client, string gtin, CancellationToken token)
    {
        if (GlobalTradeItemNumber.Normalize(gtin) is not string key) return [];
        string code = MedicationPackageCode.RetailDigits(key);
        using var search = JsonDocument.Parse(await client.GetByteArrayAsync(
            $"{Api}search-filter?q=%22{code}%22&size=6", token).ConfigureAwait(false));
        if (!search.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Unexpected NIH supplement search response.");
        var candidates = hits.EnumerateArray().Where(h => h.TryGetProperty("_id", out var n) &&
                int.TryParse(n.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0)
            .OrderBy(h => h.TryGetProperty("_source", out var source) && Discontinued(source))
            .Select(h => int.Parse(h.GetProperty("_id").ToString(), CultureInfo.InvariantCulture))
            .Distinct().Take(4).ToArray();
        if (hits.GetArrayLength() > 0 && candidates.Length == 0)
            throw new InvalidDataException("Missing NIH supplement label numbers.");

        var results = await Task.WhenAll(candidates.Select(async id =>
        {
            using var document = JsonDocument.Parse(await client.GetByteArrayAsync(
                $"{Api}label/{id.ToString(CultureInfo.InvariantCulture)}", token).ConfigureAwait(false));
            return Match(document.RootElement, id, key);
        })).ConfigureAwait(false);
        return results.OfType<MedicationPackageMatch>().DistinctBy(m => (m.Name, m.Details)).ToArray();
    }

    private static bool Discontinued(JsonElement row) =>
        row.TryGetProperty("offMarket", out var flag) && (flag.ValueKind == JsonValueKind.True || flag.ToString() == "1");

    private static MedicationPackageMatch? Match(JsonElement row, int id, string key)
    {
        if (!row.TryGetProperty("id", out var identifier) || identifier.ToString() != id.ToString(CultureInfo.InvariantCulture) ||
            GlobalTradeItemNumber.Normalize(Text(row, "upcSku")) != key || Text(row, "fullName") is not { } name)
            return null;
        var brand = Text(row, "brandName");
        if (brand != null && !name.StartsWith(brand, StringComparison.OrdinalIgnoreCase)) name = $"{brand} {name}";
        var pack = row.TryGetProperty("netContents", out var list) && list.ValueKind == JsonValueKind.Array &&
            list.GetArrayLength() > 0 ? Text(list[0], "display") : null;
        var form = row.TryGetProperty("physicalState", out var state) ? Text(state, "langualCodeDescription") : null;
        var details = new[] { pack, form, Discontinued(row) ? "Archived label" : null };
        return new(name, "US · NIH supplement labels", $"DSLD {id}",
            string.Join(" · ", details.Where(s => !string.IsNullOrWhiteSpace(s))));
    }

    private static string? Text(JsonElement row, string field) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(field, out var item) &&
        item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 and <= 300 } text &&
        !text.Any(char.IsControl) ? text : null;
}
