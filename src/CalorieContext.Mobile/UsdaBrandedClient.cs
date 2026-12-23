using System.Globalization;
using System.Net;
using System.Text.Json;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum UsdaLookupStatus { Found, NotFound, KeyRejected, RateLimited, Unavailable }

internal readonly record struct UsdaLookup<T>(UsdaLookupStatus Status, T? Value = null) where T : class;

internal sealed record UsdaBrandedResult(int FdcId, string Name, string? Brand, string? Serving, string? Barcode);

internal sealed class UsdaBrandedClient(HttpClient client)
{
    internal const string SourceOption = "USDA Branded (online)";
    internal const int KeyLengthLimit = 128;
    private const string Api = "https://api.nal.usda.gov/fdc/v1";
    private const int PageSize = 30;
    private static readonly int[] BarcodeLengths = [14, 13, 12, 8];
    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    internal static UsdaBrandedClient Shared { get; } = new(SharedClient);

    internal static bool ValidKey(string key) => key.Length is > 0 and <= KeyLengthLimit &&
        key.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    internal static Uri SourceUri(int fdcId) => new($"https://fdc.nal.usda.gov/food-details/{fdcId}/nutrients");

    internal Task<UsdaLookup<UsdaBrandedResult[]>> SearchAsync(string query, string key, CancellationToken cancellationToken) =>
        RequestAsync(SearchPath(query.Trim()), key, root => ReadResults(root), cancellationToken);

    internal async Task<UsdaLookup<UsdaBrandedResult[]>> SearchBarcodeAsync(string barcode, string key, CancellationToken cancellationToken)
    {
        if (GlobalTradeItemNumber.Normalize(barcode) is not string canonical)
            return new(UsdaLookupStatus.NotFound);

        // FDC indexes the stored digits. Try other valid lengths when the canonical form did not find a match.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        string digits = canonical.TrimStart('0');
        try
        {
            foreach (int length in BarcodeLengths)
            {
                if (digits.Length > length)
                    continue;
                var result = await RequestAsync(SearchPath(digits.PadLeft(length, '0')), key,
                    root => ReadResults(root, canonical), deadline.Token).ConfigureAwait(false);
                if (result.Status != UsdaLookupStatus.Found || result.Value is { Length: > 0 })
                    return result;
            }
            return new(UsdaLookupStatus.NotFound);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(UsdaLookupStatus.Unavailable);
        }
    }

    internal Task<UsdaLookup<SavedProduct>> FindAsync(int fdcId, string key, CancellationToken cancellationToken) =>
        RequestAsync($"food/{fdcId}", key, food => ReadProduct(food, fdcId), cancellationToken);

    internal async Task<UsdaLookup<SavedProduct>> FindBarcodeProductAsync(int fdcId, string barcode, string key,
        CancellationToken cancellationToken)
    {
        if (GlobalTradeItemNumber.Normalize(barcode) is not string canonical)
            return new(UsdaLookupStatus.NotFound);
        var result = await FindAsync(fdcId, key, cancellationToken).ConfigureAwait(false);
        return result.Value is { } product && product.Barcode != canonical ? new(UsdaLookupStatus.NotFound) : result;
    }

    private static string SearchPath(string query) => $"foods/search?dataType=Branded&pageSize={PageSize}&query={Uri.EscapeDataString(query)}";

    private async Task<UsdaLookup<T>> RequestAsync<T>(string path, string key, Func<JsonElement, T?> read,
        CancellationToken cancellationToken) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ValidKey(key))
            return new(UsdaLookupStatus.KeyRejected);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api}/{path}");
        request.Headers.Add("X-Api-Key", key);
        try
        {
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            // Never interpret a partial or pending result as a complete search or label.
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return new(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => UsdaLookupStatus.KeyRejected,
                    HttpStatusCode.TooManyRequests => UsdaLookupStatus.RateLimited,
                    HttpStatusCode.NotFound => UsdaLookupStatus.NotFound,
                    _ => UsdaLookupStatus.Unavailable
                });
            }
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            return read(document.RootElement) is { } result ? new(UsdaLookupStatus.Found, result) : new(UsdaLookupStatus.Unavailable);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(UsdaLookupStatus.Unavailable);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(UsdaLookupStatus.Unavailable);
        }
    }

    private static UsdaBrandedResult[]? ReadResults(JsonElement root, string? barcode = null)
    {
        var foods = Get(root, "foods");
        return foods.ValueKind == JsonValueKind.Array
            ? foods.EnumerateArray().Select(ReadResult).OfType<UsdaBrandedResult>()
                .Where(item => barcode is null || item.Barcode == barcode).DistinctBy(item => item.FdcId).Take(PageSize).ToArray()
            : null;
    }

    private static UsdaBrandedResult? ReadResult(JsonElement food)
    {
        if (Text(food, "dataType") != "Branded" || Id(Get(food, "fdcId")) is not int id || Text(food, "description") is not string name)
            return null;
        string? brand = Text(food, "brandName") ?? Text(food, "brandOwner");
        return new(id, Limit(name, 150), brand is null ? null : Limit(brand, 120), DescribeServing(food),
            GlobalTradeItemNumber.Normalize(Text(food, "gtinUpc")));
    }

    private static SavedProduct? ReadProduct(JsonElement food, int fdcId)
    {
        if (ReadResult(food) is not { } result || result.FdcId != fdcId)
            return null;

        var label = Get(food, "labelNutrients");
        bool hasLabel = label.ValueKind == JsonValueKind.Object && label.EnumerateObject().Any(nutrient =>
            Number(Get(nutrient.Value, "value")) is not null);
        string? unit = MeasureUnit(food);
        double? size = Number(Get(food, "servingSize"));
        bool hasMeasuredServing = unit is not null && size is > 0;
        bool useServing = hasLabel || hasMeasuredServing;
        // USDA standardizes these nutrients per 100 g or 100 mL. Scale only within the reported unit.
        double? scale = hasMeasuredServing ? size / 100 : useServing ? null : 1;
        string serving = useServing ? result.Serving ?? "1 label serving"
            : unit is null ? "USDA reference amount (100 units)" : $"100 {unit}";

        var amounts = new Dictionary<(int Id, string Unit), double>();
        var nutrients = Get(food, "foodNutrients");
        if (nutrients.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in nutrients.EnumerateArray())
            {
                var nutrient = Get(value, "nutrient");
                if (Id(Get(nutrient, "id")) is int id && Text(nutrient, "unitName") is string amountUnit
                    && Number(Get(value, "amount")) is double amount)
                    amounts.TryAdd((id, amountUnit.Replace('µ', 'u').Replace('μ', 'u').ToUpperInvariant()), amount);
            }
        }

        double? Standard(int id, string unitName) => amounts.TryGetValue((id, unitName), out double amount)
            ? EnergyBalance.Known(amount * scale) : null;
        double? Label(string name) => Number(Get(Get(label, name), "value"));
        double? Nutrient(int id, string unitName, string labelName) => Label(labelName) ?? Standard(id, unitName);

        var provenance = new ProductProvenance(ProductSource.UsdaBranded, result.Barcode)
        {
            FdcId = fdcId,
            Brand = result.Brand,
            ReportedServing = useServing ? null : result.Serving,
            MillilitresPerServing = unit == "mL" ? (hasMeasuredServing ? size : useServing ? null : 100) : null
        };
        var nutrition = new Nutrition(Nutrient(1008, "KCAL", "calories") ?? Standard(1062, "KJ") / 4.184,
            Nutrient(1003, "G", "protein"), Nutrient(1005, "G", "carbohydrates"), Nutrient(1004, "G", "fat"))
        {
            Details = new NutritionDetails(Nutrient(1258, "G", "saturatedFat"), Nutrient(1257, "G", "transFat"),
                Nutrient(1253, "MG", "cholesterol"), Nutrient(1093, "MG", "sodium"), Nutrient(1079, "G", "fiber"),
                Nutrient(2000, "G", "sugars"), Nutrient(1235, "G", "addedSugar"), Standard(1114, "UG"),
                Nutrient(1087, "MG", "calcium"), Nutrient(1089, "MG", "iron"), Nutrient(1092, "MG", "potassium"),
                Standard(1091, "MG"), Standard(1090, "MG"), Standard(1095, "MG"), Standard(1103, "UG"))
            {
                VitaminC = Standard(1162, "MG"),
                VitaminB12 = Standard(1178, "UG"),
                TotalFolate = Standard(1177, "UG"),
                Copper = Standard(1098, "MG"),
                Manganese = Standard(1101, "MG"),
                Ingredients = NutritionDetails.NormalizeIngredients(Text(food, "ingredients")),
                ProductSource = provenance,
                ServingMeasurements = unit == "g" && (hasMeasuredServing || !useServing)
                    ? new(hasMeasuredServing ? size : 100, null) : null
            }
        };
        return new(fdcId.ToString(CultureInfo.InvariantCulture), result.Name, serving, nutrition) { Source = ProductSource.UsdaBranded };
    }

    private static string? DescribeServing(JsonElement food)
    {
        string? household = Text(food, "householdServingFullText");
        string? unit = MeasureUnit(food) ?? Text(food, "servingSizeUnit");
        var size = Number(Get(food, "servingSize"));
        if (size is not > 0 || unit is null)
            return household is null ? null : Limit(household, 120);

        string measured = $"{size:G} {unit}";
        if (household is null)
            return Limit(measured, 120);
        string compact = household.Replace(" ", "", StringComparison.Ordinal);
        string amount = FormattableString.Invariant($"{size:G}{unit}");
        return compact.Equals(amount, StringComparison.OrdinalIgnoreCase) || compact.Contains($"({amount})", StringComparison.OrdinalIgnoreCase)
            ? Limit(household, 120) : $"{Limit(household, 86)} ({Limit(measured, 31)})";
    }

    private static string? MeasureUnit(JsonElement food) => Text(food, "servingSizeUnit")?.ToUpperInvariant() switch
    {
        "G" or "GRM" or "GRAM" or "GRAMS" => "g",
        "ML" or "MLT" or "MILLILITER" or "MILLILITERS" or "MILLILITRE" or "MILLILITRES" => "mL",
        _ => null
    };

    private static JsonElement Get(JsonElement item, string property) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(property, out var value) ? value : default;

    private static string? Text(JsonElement item, string property) => Get(item, property) is { ValueKind: JsonValueKind.String } value
        && value.GetString()?.Trim() is { Length: > 0 } text ? text : null;

    private static int? Id(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id) && id > 0 ? id : null;

    private static double? Number(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number)
        && double.IsFinite(number) && number >= 0 ? number : null;

    internal static string Limit(string value, int length) => value.Length <= length ? value : value[..length].TrimEnd();
}
