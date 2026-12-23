using System.Globalization;
using System.Net;
using System.Text.Json;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum ProductLookupStatus { Found, NotFound, Incomplete, Unavailable }

internal readonly record struct ProductLookup(ProductLookupStatus Status, SavedProduct? Product = null);

internal sealed class OpenFoodFactsClient(HttpClient client, string appVersion)
{
    internal const string Attribution = "Data from Open Food Facts · Open Database License (ODbL)";
    private const string Site = "https://world.openfoodfacts.org";
    private const string Fields = "code,product_type,product_name,brands,serving_size,nutrition,ingredients_text_en,manufacturing_places,manufacturing_places_tags";
    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 512 * 1024
    };

    internal static OpenFoodFactsClient Create(string appVersion) => new(SharedClient, appVersion);

    internal static Uri SourceUri(string barcode) => new($"{Site}/product/{ProviderBarcode(barcode)}");

    internal async Task<ProductLookup> FindAsync(string barcode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (GlobalTradeItemNumber.Normalize(barcode) is not string canonical)
            return new(ProductLookupStatus.NotFound);

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{Site}/api/v3.6/product/{ProviderBarcode(canonical)}.json?product_type=food&fields={Fields}");
        request.Headers.UserAgent.ParseAdd($"CalorieContext/{appVersion} (+https://github.com/Lolliesoft/Nutrition/issues)");
        try
        {
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new(ProductLookupStatus.NotFound);
            // Only a complete GET is a label, even if a partial body parses as JSON.
            if (response.StatusCode != HttpStatusCode.OK)
                return new(ProductLookupStatus.Unavailable);

            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            return ReadProduct(document.RootElement, canonical);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(ProductLookupStatus.Unavailable);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(ProductLookupStatus.Unavailable);
        }
    }

    private static ProductLookup ReadProduct(JsonElement root, string canonical)
    {
        var product = Get(root, "product");
        if (product.ValueKind != JsonValueKind.Object)
            return new(Text(Get(root, "result"), "id") == "product_not_found"
                ? ProductLookupStatus.NotFound : ProductLookupStatus.Unavailable);

        if (GlobalTradeItemNumber.Normalize(Text(product, "code") ?? Text(root, "code")) != canonical
            || Text(product, "product_type") is string type && type != "food")
            return new(ProductLookupStatus.NotFound);

        string? name = Text(product, "product_name");
        var sets = Get(Get(product, "nutrition"), "input_sets");
        if (name is null || sets.ValueKind != JsonValueKind.Array)
            return new(ProductLookupStatus.Incomplete);
        if (Text(product, "brands") is string brand && !name.StartsWith(brand, StringComparison.OrdinalIgnoreCase))
            name = $"{brand} · {name}";
        string? ingredients = NutritionDetails.NormalizeIngredients(Text(product, "ingredients_text_en"));
        var manufacturing = HasCanadianManufacturing(product)
            ? new ProductProvenance(ProductSource.OpenFoodFacts, canonical) { CanadianManufacturingListed = true }
            : null;

        var packaging = sets.EnumerateArray()
            .Where(set => Text(set, "preparation") == "as_sold" && Text(set, "source") is "packaging" or "manufacturer")
            .OrderByDescending(set => Text(set, "per") == "serving")
            .ThenByDescending(set => Text(set, "source") == "packaging");
        foreach (var set in packaging)
        {
            var serving = ReadServing(set, product);
            var nutrients = Get(set, "nutrients");
            var nutrition = ReadNutrition(nutrients);
            if (serving is null || nutrition.Calories is null)
                continue;

            nutrition = nutrition with { Details = nutrition.Details with { Ingredients = ingredients, ProductSource = manufacturing } };
            return new(ProductLookupStatus.Found, new SavedProduct(canonical, Limit(name, 150), Limit(serving, 90), nutrition)
            {
                Source = ProductSource.OpenFoodFacts
            });
        }
        return new(ProductLookupStatus.Incomplete);
    }

    private static bool HasCanadianManufacturing(JsonElement product)
    {
        var tags = Get(product, "manufacturing_places_tags");
        if (tags.ValueKind == JsonValueKind.Array && tags.EnumerateArray().Any(tag =>
            tag.ValueKind == JsonValueKind.String && tag.GetString()?.Trim().ToLowerInvariant() is "canada" or "en:canada" or "fr:canada"))
            return true;

        var places = Text(product, "manufacturing_places");
        return places is not null && places.Split([',', ';'], StringSplitOptions.TrimEntries)
            .Any(place => place.Equals("Canada", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadServing(JsonElement set, JsonElement product)
    {
        return Text(set, "per") switch
        {
            "100g" when Text(set, "per_unit")?.Equals("ml", StringComparison.OrdinalIgnoreCase) == true => "100 mL",
            "100g" => "100 g",
            "100ml" => "100 mL",
            "serving" => LabelQuantity(set) ?? Text(product, "serving_size"),
            _ => null
        };
    }

    private static string? LabelQuantity(JsonElement set)
    {
        string? unit = Text(set, "per_unit")?.ToLowerInvariant() switch
        {
            "g" => "g", "kg" => "kg", "mg" => "mg", "ml" => "mL", "cl" => "cL", "l" => "L",
            _ => null
        };
        return unit is not null && Number(Get(set, "per_quantity")) is double amount && amount > 0
            ? $"{amount:0.####} {unit}" : null;
    }

    private static Nutrition ReadNutrition(JsonElement nutrients)
    {
        var calories = Calories("energy-kcal") ?? Calories("energy-kj") ?? Calories("energy");
        return new Nutrition(calories, Grams("proteins"), Grams("carbohydrates"), Grams("fat"))
        {
            Details = new NutritionDetails(
                Grams("saturated-fat"), Grams("trans-fat"), Mg("cholesterol"), Mg("sodium"),
                Grams("fiber"), Grams("sugars"), Grams("added-sugars"), Mcg("vitamin-d"),
                Mg("calcium"), Mg("iron"), Mg("potassium"), Mg("phosphorus"), Mg("magnesium"), Mg("zinc"), Mcg("selenium"))
            {
                VitaminC = Mg("vitamin-c"),
                VitaminB12 = Mcg("vitamin-b12"),
                TotalFolate = Mcg("folates"),
                Copper = Mg("copper"),
                Manganese = Mg("manganese")
            }
        };

        double? Grams(string name) => Mass(name, 1);
        double? Mg(string name) => Mass(name, 1000);
        double? Mcg(string name) => Mass(name, 1_000_000);

        double? Mass(string name, double outputUnitsPerGram)
        {
            var (amount, unit) = Declared(name);
            double? grams = unit switch
            {
                "g" => amount,
                "mg" => amount / 1000,
                "mcg" or "ug" or "µg" or "μg" => amount / 1_000_000,
                _ => null
            };
            return EnergyBalance.Known(grams * outputUnitsPerGram);
        }

        double? Calories(string name)
        {
            var (amount, unit) = Declared(name);
            return unit switch { "kcal" => amount, "kj" => amount / 4.184, _ => null };
        }

        (double? Amount, string? Unit) Declared(string name)
        {
            var nutrient = Get(nutrients, name);
            var modifier = Text(nutrient, "modifier");
            return modifier is null or "="
                ? (Number(Get(nutrient, "value")), Text(nutrient, "unit")?.ToLowerInvariant())
                : (null, null);
        }
    }

    private static string ProviderBarcode(string canonical)
    {
        string significantDigits = canonical.TrimStart('0');
        return significantDigits.PadLeft(significantDigits.Length <= 8 ? 8 : 13, '0');
    }

    private static JsonElement Get(JsonElement item, string property) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(property, out var value) ? value : default;

    private static string? Text(JsonElement item, string property)
    {
        var value = Get(item, property);
        string? text = value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static double? Number(JsonElement item)
    {
        double amount;
        bool valid = item.ValueKind == JsonValueKind.Number ? item.TryGetDouble(out amount)
            : double.TryParse(item.ValueKind == JsonValueKind.String ? item.GetString() : null,
                NumberStyles.Float, CultureInfo.InvariantCulture, out amount);
        return valid && EnergyBalance.Known(amount) is >= 0 ? amount : null;
    }

    private static string Limit(string value, int maxLength) =>
        value.Length > maxLength ? value[..maxLength].TrimEnd() : value;
}
