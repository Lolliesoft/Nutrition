using System.Net;
using System.Text;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileOpenFoodFactsChecks
{
    private const string Upc = "036000291452";
    private const string Canonical = "00036000291452";

    internal static async Task RunAsync()
    {
        const string payload = """
            {
              "code": "0036000291452",
              "product": {
                "product_type": "food", "product_name": "Plain cereal", "brands": "Example",
                "serving_size": "40 g",
                "ingredients_text_en": "Wheat flour. Contains milk.",
                "manufacturing_places_tags": ["en:canada"],
                "nutrition": { "input_sets": [
                  {"source":"estimate","preparation":"as_sold","per":"serving","nutrients":{"energy-kcal":{"value":1,"unit":"kcal"}}},
                  {"source":"packaging","preparation":"as_prepared","per":"serving","nutrients":{"energy-kcal":{"value":2,"unit":"kcal"}}},
                  {"source":"packaging","preparation":"as_sold","per":"100g","nutrients":{"energy-kcal":{"value":400,"unit":"kcal"}}},
                  {"source":"packaging","preparation":"as_sold","per":"serving","per_quantity":30,"per_unit":"g","nutrients":{
                    "energy-kj":{"value":418.4,"unit":"kJ"}, "proteins":{"value":3000,"unit":"mg"},
                    "fat":{"value":0,"unit":"g"}, "sodium":{"value":0.12,"unit":"g"},
                    "zinc":{"value":2000,"unit":"µg"}, "magnesium":{"value":50,"unit":"mg"},
                    "selenium":{"value":4.5,"unit":"µg"}, "sugars":{"value":1,"unit":"g","modifier":"<"},
                    "vitamin-c":{"value":0.02,"unit":"g"}, "vitamin-b12":{"value":0,"unit":"µg"},
                    "folates":{"value":80,"unit":"µg"}, "vitamin-b9":{"value":140,"unit":"µg"},
                    "copper":{"value":0.5,"unit":"mg"}, "manganese":{"value":1.25,"unit":"mg"}
                  }}
                ]}
              }
            }
            """;
        using var http = new HttpClient(new FixtureHandler((request, _) =>
        {
            Require(request.Method == HttpMethod.Get && request.RequestUri is { } uri &&
                uri.Host == "world.openfoodfacts.org" && uri.AbsolutePath == "/api/v3.6/product/0036000291452.json" &&
                uri.Query.StartsWith("?product_type=food&fields=", StringComparison.Ordinal) &&
                uri.Query.Contains(",ingredients_text_en", StringComparison.Ordinal) &&
                request.Headers.UserAgent.ToString().StartsWith("CalorieContext/0.7.18 ", StringComparison.Ordinal),
                "The lookup requests the exact product by its Open Food Facts code with the app's identity.");
            return Task.FromResult(Json(payload));
        }));
        var lookup = await new OpenFoodFactsClient(http, "0.7.18").FindAsync(Upc, default);
        Require(lookup.Status == ProductLookupStatus.Found && lookup.Product is
            {
                Barcode: Canonical, Name: "Example · Plain cereal", Serving: "30 g", Source: ProductSource.OpenFoodFacts,
                HasCanadianManufacturing: true,
                Nutrition: { Calories: > 99.99 and < 100.01, Protein: 3, Carbs: null, Fat: 0,
                    Details: { Sodium: 120, Zinc: 2, Magnesium: 50, Selenium: 4.5, TotalSugars: null,
                        VitaminC: 20, VitaminB12: 0, TotalFolate: 80, Copper: 0.5, Manganese: 1.25,
                        Ingredients: "Wheat flour. Contains milk." } }
            }, "The matched product keeps its English ingredients, uses one declared serving, and preserves missing and zero amounts.");

        var soldInCanada = await ReadAsync(payload.Replace("manufacturing_places_tags", "countries_tags", StringComparison.Ordinal));
        var madeInCanada = await ReadAsync(payload.Replace("\"manufacturing_places_tags\": [\"en:canada\"]",
            "\"manufacturing_places\": \"Ottawa, Canada\"", StringComparison.Ordinal));
        Require(soldInCanada.Product is { HasCanadianManufacturing: false } && madeInCanada.Product is { HasCanadianManufacturing: true },
            "The Canadian flag uses manufacturing fields, including unstructured locations, rather than the country of sale.");

        var volume = await ReadAsync(payload.Replace("\"per\":\"serving\",\"per_quantity\":30,\"per_unit\":\"g\"",
            "\"per\":\"100g\",\"per_unit\":\"ml\"", StringComparison.Ordinal)
            .Replace("\"value\":400", "\"value\":null", StringComparison.Ordinal));
        Require(volume.Product is { Serving: "100 mL", Nutrition.Calories: > 99.99 and < 100.01 },
            "A label declared per 100 mL remains a volume serving.");
        Require((await ReadAsync(payload.Replace("0036000291452", "3017620422003", StringComparison.Ordinal))).Status
            == ProductLookupStatus.NotFound, "A different barcode cannot be logged as the requested product.");
        Require((await ReadAsync(payload.Replace("\"packaging\"", "\"other\"", StringComparison.Ordinal))).Status
            == ProductLookupStatus.Incomplete, "An undeclared or incomplete label can fall back to manual entry.");
        Require((await ReadAsync("", HttpStatusCode.NotFound)).Status == ProductLookupStatus.NotFound
            && (await ReadAsync("", HttpStatusCode.TooManyRequests)).Status == ProductLookupStatus.Unavailable
            && (await ReadAsync("{malformed")).Status == ProductLookupStatus.Unavailable,
            "Missing products, rate limits and unreadable responses produce distinct fallback states.");

        CheckOfflineStore(lookup.Product!);
        Console.WriteLine("Android Open Food Facts checks passed for serving units, Canadian manufacturing, source separation, and offline backup.");
    }

    private static async Task<ProductLookup> ReadAsync(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var http = new HttpClient(new FixtureHandler((_, _) => Task.FromResult(Json(body, status))));
        return await new OpenFoodFactsClient(http, "0.7.18").FindAsync(Upc, default);
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static void CheckOfflineStore(SavedProduct found)
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-open-food-facts-");
        try
        {
            string path = Path.Combine(folder.FullName, "legacy.sqlite");
            var original = new DiaryStore(path);
            var manual = found with { Name = "My cereal", Source = ProductSource.MyLabels };
            Require(original.SaveProduct(manual, editing: false), "The earlier diary has a manually entered label.");
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                db.Open();
                using var sql = db.CreateCommand();
                sql.CommandText = MobileIterationChecks.RemoveIterationTables + "DROP TABLE open_food_facts_products; PRAGMA user_version = 7;";
                sql.ExecuteNonQuery();
            }

            var diary = new DiaryStore(path);
            Require(diary.ReadBarcodeProducts(Upc).Single() == manual && diary.SaveProduct(found, editing: false),
                "Upgrading preserves My labels and lets you save a second source for the same barcode.");
            Require(diary.ReadProducts().SequenceEqual(new[] { manual, found }),
                "Both labels can be searched offline with their own sources.");

            var day = new DateOnly(2026, 12, 6);
            diary.Save(found.ForDiary(day, "Breakfast", 2));
            using var zip = new MemoryStream();
            diary.ExportBackup(zip, folder.FullName, DateTimeOffset.UnixEpoch);
            zip.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(zip, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(backup, folder.FullName, saveRecovery: null);
            Require(restored.ReadBarcodeProducts(Upc).SequenceEqual(new[] { manual, found })
                && restored.ReadBarcodeProducts(Upc).Single(product => product.Source == ProductSource.OpenFoodFacts).HasCanadianManufacturing
                && !manual.HasCanadianManufacturing
                && restored.ReadDay(day).Single().Nutrition is
                    { Calories: > 199.99 and < 200.01, Details: { Zinc: 4, ProductSource: { Source: ProductSource.OpenFoodFacts,
                        Barcode: Canonical, CanadianManufacturingListed: true } } },
                "An Android backup restores both label sources and the scaled diary snapshot with its provenance.");
            restored.DeleteProduct(Canonical, ProductSource.OpenFoodFacts);
            Require(restored.ReadBarcodeProducts(Upc).Single() == manual &&
                restored.ReadDay(day).Single().Nutrition.Details.ProductSource?.Source == ProductSource.OpenFoodFacts,
                "Removing the downloaded label preserves the manual label and the logged snapshot.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class FixtureHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            reply(request, cancellationToken);
    }
}
