using System.Net;
using CalorieContext.Mobile;

internal static class MobileOfflineLookupChecks
{
    private const string Code = "027000612323";
    private const string Key = "fixture-key";
    private const string Search = """
        {"foods":[{"fdcId":2744380,"description":"Vegetable oil","dataType":"Branded","gtinUpc":"027000612323"}]}
        """;
    private const string Label = """
        {"fdcId":2744380,"description":"Vegetable oil","dataType":"Branded","gtinUpc":"027000612323",
         "servingSize":15,"servingSizeUnit":"MLT","labelNutrients":{"calories":{"value":120}}}
        """;
    private const string OpenLabel = """
        {"code":"027000612323","product":{"product_name":"Oil","nutrition":{"input_sets":[
          {"source":"packaging","preparation":"as_sold","per":"100ml","nutrients":{"energy-kcal":{"value":800,"unit":"kcal"}}}
        ]}}}
        """;

    internal static async Task RunAsync()
    {
        await UnavailableAsync(_ => throw new HttpRequestException("Offline"));
        await UnavailableAsync(_ => throw new TaskCanceledException("Transport timeout"));
        await UnavailableAsync(_ => new(HttpStatusCode.OK) { Content = new InterruptedBody() });
        await UnavailableAsync(_ => Json("""{"foods":[{"fdcId":2744380"""));
        await UnavailableAsync(request => Json(request.RequestUri!.Host == "world.openfoodfacts.org" ? OpenLabel :
            request.RequestUri.AbsolutePath.EndsWith("/search", StringComparison.Ordinal) ? Search : Label, HttpStatusCode.PartialContent));
        await CancellationAsync();
        await OfflineEditionAsync();
        Console.WriteLine("Android offline lookup passed for lost connections, partial replies, cancellation, local editions and retry.");
    }

    private static async Task UnavailableAsync(Func<HttpRequestMessage, HttpResponseMessage> fault)
    {
        var transport = new Transport(fault);
        using var http = new HttpClient(transport);
        var usda = new UsdaBrandedClient(http);
        var open = await new OpenFoodFactsClient(http, "1.0").FindAsync(Code, default);
        var search = await usda.SearchAsync("oil", Key, default);
        var scan = await usda.SearchBarcodeAsync(Code, Key, default);
        var details = await usda.FindBarcodeProductAsync(2744380, Code, Key, default);
        Require(open is { Status: ProductLookupStatus.Unavailable, Product: null }
            && search is { Status: UsdaLookupStatus.Unavailable, Value: null }
            && scan is { Status: UsdaLookupStatus.Unavailable, Value: null }
            && details is { Status: UsdaLookupStatus.Unavailable, Value: null }
            && transport.Count == 4, "An interrupted lookup must not report no match, yield a partial label or keep trying UPC variants.");
    }

    private static async Task CancellationAsync()
    {
        using var cancel = new CancellationTokenSource();
        var transport = new Transport(_ =>
        {
            cancel.Cancel();
            throw new IOException("Connection closed during cancellation");
        });
        using var http = new HttpClient(transport);
        var usda = new UsdaBrandedClient(http);
        var open = new OpenFoodFactsClient(http, "1.0");
        await MustCancelAsync(usda.SearchBarcodeAsync(Code, Key, cancel.Token));
        await MustCancelAsync(usda.FindAsync(2744380, Key, cancel.Token));
        await MustCancelAsync(open.FindAsync(Code, cancel.Token));
        Require(transport.Count == 1, "A cancelled page cannot start another lookup.");

        using var late = new CancellationTokenSource();
        using var lateHttp = new HttpClient(new Transport(_ =>
        {
            late.Cancel();
            return new(HttpStatusCode.NotFound);
        }));
        await MustCancelAsync(new OpenFoodFactsClient(lateHttp, "1.0").FindAsync(Code, late.Token));
    }

    private static async Task MustCancelAsync(Task request)
    {
        try { await request; }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException("A user-cancelled lookup cannot publish a match or an error.");
    }

    private static async Task OfflineEditionAsync()
    {
        var catalog = new BrandedCatalog(Path.Combine(AppContext.BaseDirectory, BrandedCatalog.FileName));
        var editions = catalog.Barcode(Code);
        Require(editions.Length > 1 && !BarcodeLookup.UseNetwork(false, true, editions.Length > 0),
            "An offline hit bypasses automatic online lookup.");
        int details = 0;
        using var http = new HttpClient(new Transport(request =>
        {
            if (request.RequestUri!.Host == "world.openfoodfacts.org") throw new HttpRequestException("Provider offline");
            if (request.RequestUri.AbsolutePath.EndsWith("/search", StringComparison.Ordinal)) return Json(Search);
            return ++details == 1 ? new(HttpStatusCode.OK) { Content = new InterruptedBody() } : Json(Label);
        }));
        var usda = new UsdaBrandedClient(http);
        var off = new OpenFoodFactsClient(http, "1.0").FindAsync(Code, default);
        var hits = usda.SearchBarcodeAsync(Code, Key, default);
        await Task.WhenAll(off, hits);
        var match = (await hits).Value!.Single();
        var local = editions.Single(v => BarcodeLookup.SameEdition(v, match));
        Require((await off).Status == ProductLookupStatus.Unavailable
            && !BarcodeLookup.SameEdition(local, match with { Barcode = "00036000291452" })
            && BarcodeLookup.OtherLabels(editions, [], [match]).SequenceEqual(editions.Where(v => v != local)),
            "One failed provider leaves the other intact. Only the same barcode and FDC edition share a row.");

        var failed = await usda.FindBarcodeProductAsync(match.FdcId, Code, Key, default);
        var product = catalog.Load(local);
        var entry = product.ForDiary(new DateOnly(2026, 12, 22), "Lunch", 1);
        Require(failed.Status == UsdaLookupStatus.Unavailable && details == 1
            && entry.Nutrition is { Calories: > 0, Details.ProductSource: { FdcId: 2744380, OfflineEdition: true } },
            "The offline portion remains available with its provenance after a dropped online review.");
        var recovered = await usda.FindBarcodeProductAsync(match.FdcId, Code, Key, default);
        Require(recovered is { Status: UsdaLookupStatus.Found, Value.Nutrition.Calories: 120 } && details == 2
            && catalog.Load(local) == product, "Retrying a review loads the full response and leaves the offline label untouched.");
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body) };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Transport(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        internal int Count { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            return Task.FromResult(reply(request));
        }
    }

    private sealed class InterruptedBody : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync("{\"product\":{"u8.ToArray());
            throw new IOException("Disconnected mid-response");
        }
    }
}
