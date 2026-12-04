using System.Collections.Concurrent;
using System.Net;
using NutritionDiary.Wpf;

const string canadianNotice = "https://recalls-rappels.canada.ca/en/alert-recall/example-pantry-recall";
const string fdaNotice = "https://www.fda.gov/safety/recalls-market-withdrawals-safety-alerts/example-pantry-recall";
const string rangeNotice = "https://www.fda.gov/safety/recalls-market-withdrawals-safety-alerts/example-date-ranges";
const string missingNotice = "https://www.fda.gov/safety/recalls-market-withdrawals-safety-alerts/example-link-unavailable";
const string proseNotice = "https://www.fda.gov/safety/recalls-market-withdrawals-safety-alerts/example-prose";
const string foreignNotice = "https://example.com/safety/recalls-market-withdrawals-safety-alerts/example-pantry-recall";
const string gtin = "00614141000012";
const string nextGtin = "00614141000029";
const string thirdGtin = "00614141000036";

var canada = RecallSource.Canada;
var fda = RecallSource.UnitedStates;
using var network = new FakeNotices();
using var http = new HttpClient(network);
var clock = new FixedClock(new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero));
var directory = Directory.CreateTempSubdirectory("caloriecontext-recalls-");
network.Responses[canada.Feed.AbsoluteUri] = Feed("2026-12-01T12:00:00", canadianNotice);
network.Responses[fda.Feed.AbsoluteUri] = Feed("Tue, 01 Dec 2026 09:00:00 EST",
    fdaNotice.Replace("https:", "http:"), rangeNotice, missingNotice, proseNotice, foreignNotice);
network.Responses[canadianNotice] = """
    <main><div id="issue">Food</div><div class="field--name-field-distribution-region">
    <div class="field--item">Ontario</div><div class="field--item">Quebec</div></div>
    <table><tr><th>Product</th><th>Codes</th><th>UPC</th></tr>
    <tr><td>Soup 1 L</td><td>EXP: 2027.FEB.13<br>LOT NO: 008146</td><td>6 14141 00001 2</td></tr>
    <tr><td>Soup 500 mL</td><td>Lot No: B829</td><td>0614141000029</td></tr>
    </table></main>
    """;
network.Responses[fdaNotice] = """
    <main><h2 id="recall-announcement">Company Announcement</h2>
    <p>Product Details:</p><p>Product Name: Example Pantry Soup</p><p>Package Size/Type: 1 L</p>
    <p>UPC Code: 614141000012</p><p>Lot Number(s): 0BE1</p><p>Best By Date(s): 05/22/2027</p>
    <p>Distributed to the following States: NY, PA</p></main>
    """;
network.Responses[rangeNotice] = """
    <main><h2 id="recall-announcement">Company Announcement</h2><div><table>
    <tr><td>Pack/Size</td><td>UPC</td><td>Lot Codes</td></tr>
    <tr><td>750 g</td><td>614141000029</td><td>100-125</td></tr>
    <tr><td>1 kg</td><td>614141000036</td><td>A12-A15</td></tr>
    <tr><td>300 g</td><td>614141000012</td><td>Lot A6 plus all dates after February 1</td></tr>
    </table></div></main>
    """;
network.Responses[proseNotice] = """
    <main><h2 id="recall-announcement">Company Announcement</h2>
    <p>The notice mentions UPC 614141000036 while explaining packages marked lot S529.</p></main>
    """;
try
{
    var checker = new RecallService(directory.FullName, http, clock);
    Require(network.Requests.IsEmpty && checker.Find(gtin, null, null).Count == 0, "Opening a package performs no network requests");
    await checker.RefreshAsync();

    var crossMarket = checker.Find("6-14141-00001-2", null, "008146");
    Require(crossMarket.Count == 3 && crossMarket.All(match => !match.ExactLot), "Both markets are candidates until a market is selected");
    var caMatch = checker.Find(gtin, RecallMarket.Canada, "  008146 ").Single();
    Require(caMatch.ExactLot && caMatch.Package.Details.Contains("2027.FEB.13") &&
        caMatch.Notice.Distribution == "Ontario, Quebec", "Canadian barcode and lot are paired with their official row and distribution");
    Require(!checker.Find(gtin, RecallMarket.Canada, "8146").Single().ExactLot, "A lot's leading zeroes are significant");
    Require(!checker.Find(nextGtin, RecallMarket.Canada, "008146").Single().ExactLot, "Lot codes cannot cross product rows");
    Require(checker.Find(nextGtin, RecallMarket.Canada, "b829").Single().ExactLot, "Lot codes allow case-insensitive exact matching");
    Require(checker.Find(gtin, RecallMarket.UnitedStates, "0BE1").First().ExactLot, "FDA labelled product details support exact lots");
    Require(checker.Find(gtin, RecallMarket.UnitedStates, "008146").All(match => !match.ExactLot), "Lot codes cannot cross markets");
    Require(!checker.Find(nextGtin, RecallMarket.UnitedStates, "100-125").Single().ExactLot, "Numeric ranges stay unconfirmed");
    Require(checker.Find(thirdGtin, RecallMarket.UnitedStates, "A12-A15").All(match => !match.ExactLot), "Alphanumeric ranges stay unconfirmed");
    var mention = checker.Find(thirdGtin, RecallMarket.UnitedStates, "S529").Single(match => !match.Package.ProductListed);
    Require(!mention.ExactLot, "A prose mention cannot confirm a product or lot");
    Require(checker.Find("614141000013", null, null).Count == 0, "Bad check digits never match");
    Require(network.Requests.All(url => !url.Contains("614141") && !url.Contains("008146")) &&
        !network.Requests.Contains(foreignNotice) && network.Requests.Contains(fdaNotice), "Refresh uses only official HTTPS URLs and keeps package inputs local");
    Require(checker.FeedsFor(RecallMarket.UnitedStates).Single().Snapshot?.UnavailablePages == 1,
        "A listed page download failure is reported without hiding successfully parsed matches");

    var restarted = new RecallService(directory.FullName, http, clock);
    Require(restarted.Find(gtin, RecallMarket.Canada, "008146").Single().ExactLot, "The last downloaded notices survive restart");
    clock.UtcNow = clock.UtcNow.AddHours(25);
    var stale = restarted.Find(gtin, RecallMarket.Canada, "008146").Single();
    Require(!stale.Fresh && !stale.ExactLot, "An older cached match can still be reviewed");

    network.Responses.Remove(canadianNotice);
    network.Responses[fda.Feed.AbsoluteUri] = "<not-a-feed/>";
    await restarted.RefreshAsync();
    Require(restarted.Find(gtin, RecallMarket.Canada, "008146").Single() is { Fresh: false, ExactLot: false },
        "An unavailable notice page leaves a labelled saved possible match");
    Require(restarted.FeedsFor(RecallMarket.UnitedStates).Single().RefreshFailed &&
        restarted.Find(gtin, RecallMarket.UnitedStates, "0BE1").All(match => !match.ExactLot), "An invalid feed leaves the prior snapshot available");

    network.Responses[fda.Feed.AbsoluteUri] = Feed("Tue, 01 Dec 2026 09:00:00 EST", fdaNotice);
    network.Responses[fdaNotice] = network.Responses[fdaNotice].Replace(
        "<main>", "<main><p>This recall has been completed and FDA has terminated this recall.</p>");
    await restarted.RefreshAsync();
    Require(restarted.Find(gtin, RecallMarket.UnitedStates, "0BE1").Count == 0, "The FDA's explicit termination removes the notice from matching");
    Console.WriteLine("Recall matching, source coverage, and offline cache checks passed.");
}
finally
{
    foreach (string file in Directory.EnumerateFiles(directory.FullName)) File.Delete(file);
    directory.Delete();
}

static string Feed(string timestamp, params string[] links) => "<rss><channel>" +
    string.Concat(links.Select(link => $"<item><title>Example public notice</title><link>{link}</link><pubDate>{timestamp}</pubDate></item>")) +
    "</channel></rss>";

static void Require(bool condition, string context)
{
    if (!condition) throw new InvalidOperationException(context);
}

sealed class FakeNotices : HttpMessageHandler
{
    public Dictionary<string, string> Responses { get; } = new(StringComparer.Ordinal);
    public ConcurrentQueue<string> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string address = request.RequestUri!.AbsoluteUri;
        Requests.Enqueue(address);
        return Task.FromResult(Responses.TryGetValue(address, out var body)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;
    public override DateTimeOffset GetUtcNow() => UtcNow;
}
