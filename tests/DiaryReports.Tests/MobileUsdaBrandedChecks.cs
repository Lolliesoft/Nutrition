using System.Net;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileUsdaBrandedChecks
{
    private const string TestKey = "test-key";
    private const string SearchReply = """
        {"foods":[
          {"fdcId":2517161,"description":"Oat cereal","brandName":"Example Oats","brandOwner":"Example Company",
           "dataType":"Branded","servingSize":20,"servingSizeUnit":"GRM","householdServingFullText":"3/4 cup (20g)"},
          {"fdcId":123,"description":"A foundation result","dataType":"Foundation"},
          {"fdcId":2517161,"description":"Repeated result","dataType":"Branded"}
        ]}
        """;

    private const string CerealReply = """
        {"fdcId":2517161,"description":"Oat cereal","gtinUpc":"036000291452","brandName":"Example Oats","dataType":"Branded",
         "servingSize":20,"servingSizeUnit":"GRM","householdServingFullText":"3/4 cup (20g)","ingredients":"Whole grain oats, salt.",
         "labelNutrients":{"calories":{"value":80},"sodium":{"value":0},"fat":{"value":1.5},"protein":{"value":3}},
         "foodNutrients":[
           {"nutrient":{"id":1008,"unitName":"kcal"},"amount":391},
           {"nutrient":{"id":1005,"unitName":"g"},"amount":65},
           {"nutrient":{"id":1093,"unitName":"mg"},"amount":100},
           {"nutrient":{"id":1092,"unitName":"mg"},"amount":500},
           {"nutrient":{"id":1114,"unitName":"µg"},"amount":10},
           {"nutrient":{"id":1162,"unitName":"mg"},"amount":20},
           {"nutrient":{"id":1178,"unitName":"µg"},"amount":0},
           {"nutrient":{"id":1177,"unitName":"µg"},"amount":50},
           {"nutrient":{"id":1190,"unitName":"µg"},"amount":85},
           {"nutrient":{"id":1098,"unitName":"mg"},"amount":0.25},
           {"nutrient":{"id":1101,"unitName":"mg"},"amount":1.25},
           {"nutrient":{"id":1089,"unitName":"IU"},"amount":50}
         ]}
        """;

    private const string DrinkReply = """
        {"fdcId":300,"description":"Example milk","brandOwner":"Example Dairy","dataType":"Branded",
         "servingSize":240,"servingSizeUnit":"MLT","labelNutrients":{},"foodNutrients":[
           {"nutrient":{"id":1008,"unitName":"kcal"},"amount":50},
           {"nutrient":{"id":1087,"unitName":"mg"},"amount":120}
         ]}
        """;

    private const string UnknownBasis = """
        {"fdcId":301,"description":"Oat cereal","dataType":"Branded","servingSize":1,"servingSizeUnit":"packet",
         "labelNutrients":{"protein":{"value":2}},"foodNutrients":[
            {"nutrient":{"id":1008,"unitName":"kcal"},"amount":500}
         ]}
        """;

    internal static async Task RunAsync()
    {
        using var transport = new Stub(request =>
        {
            Require(request.Method == HttpMethod.Get && request.RequestUri is { Scheme: "https", Host: "api.nal.usda.gov" }
                && !request.RequestUri.Query.Contains(TestKey, StringComparison.Ordinal)
                && request.Headers.GetValues("X-Api-Key").Single() == TestKey,
                "USDA requests keep the key in the header and use the expected HTTPS host.");
            string path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/search", StringComparison.Ordinal))
                Require(request.RequestUri.Query.Contains("dataType=Branded", StringComparison.Ordinal)
                    && request.RequestUri.Query.Contains("query=Oat%20%26%20Co", StringComparison.Ordinal),
                    "USDA search filters to Branded and escapes the brand search term.");
            return path.Split('/')[^1] switch
            {
                "search" => Reply(SearchReply),
                "2517161" or "600" => Reply(CerealReply),
                "300" => Reply(DrinkReply),
                "301" => Reply(UnknownBasis),
                "401" => new(HttpStatusCode.Forbidden),
                "429" => new(HttpStatusCode.TooManyRequests),
                "503" => throw new HttpRequestException("Test network error"),
                _ => new(HttpStatusCode.NotFound)
            };
        });
        using var http = new HttpClient(transport);
        var provider = new UsdaBrandedClient(http);
        var search = await provider.SearchAsync("Oat & Co", TestKey, CancellationToken.None);
        Require(search.Status == UsdaLookupStatus.Found && search.Value is
            [{ FdcId: 2517161, Name: "Oat cereal", Brand: "Example Oats", Serving: "3/4 cup (20g)" }],
            "Search retains the reported household amount and filters duplicate identifiers and other USDA data types.");

        var cereal = (await provider.FindAsync(2517161, TestKey, CancellationToken.None)).Value!;
        Require(cereal is { Brand: "Example Oats", Source: ProductSource.UsdaBranded, Serving: "3/4 cup (20g)",
            Nutrition: { Calories: 80, Protein: 3, Carbs: 13, Details: { Sodium: 0, Iron: null, VitaminD: 2, Potassium: 100,
                VitaminC: 4, VitaminB12: 0, TotalFolate: 10, Copper: 0.05, Manganese: 0.25 } } },
            "USDA servings prefer the label, retain a reported zero and scale only valid remaining nutrient units.");
        var drink = (await provider.FindAsync(300, TestKey, CancellationToken.None)).Value!;
        Require(drink is { Barcode: null, Brand: "Example Dairy", Serving: "240 mL", Nutrition.Calories: 120 }
            && Math.Abs(drink.Nutrition.Details.Calcium.GetValueOrDefault() - 288) < 0.0001,
            "A volume serving scales in millilitres and needs no barcode.");
        var incomplete = (await provider.FindAsync(301, TestKey, CancellationToken.None)).Value!;
        Require(incomplete is { Serving: "1 packet", Nutrition: { Calories: null, Protein: 2 } },
            "An unsupported conversion leaves standardized nutrient values unknown for the package serving.");
        Require((await provider.FindAsync(600, TestKey, CancellationToken.None)).Status == UsdaLookupStatus.Unavailable
            && (await provider.FindAsync(401, TestKey, CancellationToken.None)).Status == UsdaLookupStatus.KeyRejected
            && (await provider.FindAsync(429, TestKey, CancellationToken.None)).Status == UsdaLookupStatus.RateLimited
            && (await provider.FindAsync(503, TestKey, CancellationToken.None)).Status == UsdaLookupStatus.Unavailable
            && (await provider.FindAsync(404, TestKey, CancellationToken.None)).Status == UsdaLookupStatus.NotFound
            && (await provider.FindAsync(2517161, "bad\nkey", CancellationToken.None)).Status == UsdaLookupStatus.KeyRejected,
            "Missing, unverified, rate-limited, invalid and unreachable results are handled safely.");

        await CheckBarcodeSearchAsync();

        var directory = Directory.CreateTempSubdirectory("CalorieContext-mobile-usda-");
        try { CheckLocalLibrary(directory.FullName, cereal, drink, incomplete); }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
        Console.WriteLine("Android USDA Branded passed for exact barcode search, key handling, servings, migration, offline library, and backup restore.");
    }

    private static async Task CheckBarcodeSearchAsync()
    {
        const string barcode = "036000291452";
        var tried = new List<string>();
        const string fuzzy = """
            {"foods":[{"fdcId":404,"description":"Unrelated","dataType":"Branded","gtinUpc":"049000006346"},
                      {"fdcId":405,"description":"Bad check digit","dataType":"Branded","gtinUpc":"00036000291453"}]}
            """;
        const string exact = """
            {"foods":[{"fdcId":404,"description":"Unrelated","dataType":"Branded","gtinUpc":"049000006346"},
                      {"fdcId":2517161,"description":"Oat cereal","dataType":"Branded","gtinUpc":"0036000291452"},
                      {"fdcId":301,"description":"Other serving","dataType":"Branded","gtinUpc":"00036000291452"},
                      {"fdcId":301,"description":"Repeated hit","dataType":"Branded","gtinUpc":"036000291452"}]}
            """;
        using var transport = new Stub(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/food/2517161", StringComparison.Ordinal))
                return Reply(CerealReply);
            if (uri.AbsolutePath.EndsWith("/food/301", StringComparison.Ordinal))
                return Reply(UnknownBasis.Replace("\"fdcId\":301", "\"fdcId\":301,\"gtinUpc\":\"049000006346\"", StringComparison.Ordinal));
            string query = uri.Query.Split('&').Single(part => part.StartsWith("query=", StringComparison.Ordinal))[6..];
            tried.Add(query);
            return Reply(query == barcode ? exact : fuzzy);
        });
        using var http = new HttpClient(transport);
        var provider = new UsdaBrandedClient(http);
        var results = await provider.SearchBarcodeAsync("0 36000-29145-2", TestKey, CancellationToken.None);
        Require(tried.SequenceEqual(["00036000291452", "0036000291452", barcode])
            && results.Value is [{ FdcId: 2517161, Barcode: "00036000291452" }, { FdcId: 301, Barcode: "00036000291452" }],
            "USDA tries equivalent UPC, EAN, and GTIN forms and displays only distinct records with the exact valid code.");
        var product = await provider.FindBarcodeProductAsync(2517161, barcode, TestKey, CancellationToken.None);
        var wrongProduct = await provider.FindBarcodeProductAsync(301, barcode, TestKey, CancellationToken.None);
        Require(product.Value is { Barcode: "00036000291452", Nutrition.Calories: 80 }
            && wrongProduct is { Status: UsdaLookupStatus.NotFound, Value: null },
            "Opening a USDA result verifies both the requested FDC ID and the exact barcode on the full label.");
        var invalid = await provider.SearchBarcodeAsync("036000291453", TestKey, CancellationToken.None);
        Require(invalid is { Status: UsdaLookupStatus.NotFound, Value: null } && tried.Count == 3,
            "Invalid check digits never send a USDA request.");
        var missing = await provider.SearchBarcodeAsync("044500975932", TestKey, CancellationToken.None);
        Require(missing is { Status: UsdaLookupStatus.NotFound, Value: null },
            "A search that returns only fuzzy matches ends without an online label.");
    }

    private static void CheckLocalLibrary(string directory, SavedProduct cereal, SavedProduct drink, SavedProduct incomplete)
    {
        var path = Path.Combine(directory, "diary.sqlite");
        var diary = new DiaryStore(path);
        var local = new SavedProduct("036000291452", "My cereal label", "35 g", new Nutrition(110, 5, 20, 2));
        var off = new SavedProduct("036000291452", "Open Food Facts cereal", "30 g", new Nutrition(105, 5, 19, 2))
        {
            Source = ProductSource.OpenFoodFacts
        };
        diary.SaveProduct(local, editing: false);
        diary.SaveProduct(off, editing: false);
        var localFavorite = FoodFavorite.ForProduct(ProductSource.MyLabels, "00036000291452");
        diary.SetFoodFavorite(localFavorite, true);
        using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            using var sql = connection.CreateCommand();
            sql.CommandText = """
                DROP TABLE usda_branded_products;
                ALTER TABLE favorite_foods RENAME TO new_favorites;
                CREATE TABLE favorite_foods (source INTEGER NOT NULL CHECK (source BETWEEN 0 AND 3),
                    food_key TEXT NOT NULL CHECK (length(food_key) > 0), PRIMARY KEY (source, food_key));
                INSERT INTO favorite_foods SELECT source, food_key FROM new_favorites;
                DROP TABLE new_favorites;
                PRAGMA user_version=26;
                """;
            sql.ExecuteNonQuery();
        }

        Require(diary.SaveProduct(cereal, editing: false) && !diary.SaveProduct(cereal, editing: false)
            && diary.SaveProduct(drink, editing: false) && diary.SaveProduct(incomplete, editing: false),
            "The previous diary upgrades and keeping the same FDC ID twice is idempotent.");
        diary.SetFoodFavorite(cereal.Favorite, true);
        Require(diary.ReadFoodFavorites().SetEquals([localFavorite, cereal.Favorite])
            && diary.ReadBarcodeProducts("0036000291452").Select(product => product.Source)
                .SequenceEqual([ProductSource.MyLabels, ProductSource.OpenFoodFacts, ProductSource.UsdaBranded]),
            "The same barcode can return all three locally saved sources without merging their labels or favorites.");

        var day = new DateOnly(2026, 12, 13);
        diary.Save(cereal.ForDiary(day, "Breakfast", 1.5));
        diary.Save(incomplete.ForDiary(day, "Breakfast", 1));
        Require(diary.ReadRecentFoods().Count == 2, "Different USDA products with the same name stay separate in Recent.");

        using var zip = new MemoryStream();
        diary.ExportBackup(zip, directory, DateTimeOffset.UtcNow);
        zip.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(zip, directory);
        var restored = new DiaryStore(Path.Combine(directory, "restored.sqlite"));
        restored.RestoreAndroidBackup(prepared, directory, saveRecovery: null);
        var saved = restored.ReadProducts().Single(product => product.Favorite == cereal.Favorite);
        var entry = restored.ReadDay(day).Single(food => food.Nutrition.Details.ProductSource?.FdcId == 2517161);
        Require(prepared.Summary.BrandedProducts == 3 && saved == cereal && restored.ReadFoodFavorites().Contains(cereal.Favorite)
            && restored.ReadBarcodeProducts("0-36000-29145-2").Single(product => product.Source == ProductSource.UsdaBranded) == cereal
            && entry is { SourceName: "USDA · Branded", Serving: "3/4 cup (20g)", Quantity: 1.5, Nutrition.Calories: 120 }
            && entry.Nutrition.Details is { Potassium: 150, ProductSource.Brand: "Example Oats" },
            "Backup restores the USDA product snapshot, source, serving, and separately logged nutrition amounts.");
        restored.DeleteProduct(cereal.Key, cereal.Source);
        Require(!restored.ReadFoodFavorites().Contains(cereal.Favorite)
            && restored.ReadBarcodeProducts("036000291452").Count == 2
            && restored.ReadDay(day).Any(food => food.Nutrition.Details.ProductSource?.FdcId == 2517161),
            "Removing the library item removes its favorite and keeps its diary snapshot.");
    }

    private static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(reply(request));
    }
}
