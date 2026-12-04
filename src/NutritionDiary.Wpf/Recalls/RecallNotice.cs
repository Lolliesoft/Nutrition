using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using CalorieContext.Core;
using HtmlAgilityPack;

namespace NutritionDiary.Wpf;

internal enum RecallMarket { Canada, UnitedStates }

internal sealed record RecallSource(RecallMarket Market, string Name, Uri Feed, string NoticePath, HealthReference Listing)
{
    internal static readonly RecallSource Canada = new(RecallMarket.Canada, "CFIA",
        new("https://recalls-rappels.canada.ca/en/feed/cfia-alerts-recalls"), "/en/alert-recall/",
        new("Canada recalls and safety alerts", "https://recalls-rappels.canada.ca/en"));
    internal static readonly RecallSource UnitedStates = new(RecallMarket.UnitedStates, "FDA",
        new("https://www.fda.gov/about-fda/contact-fda/stay-informed/rss-feeds/food-safety-recalls/rss.xml"),
        "/safety/recalls-market-withdrawals-safety-alerts/",
        new("U.S. FDA recalls and safety alerts", "https://www.fda.gov/safety/recalls-market-withdrawals-safety-alerts"));

    internal static IReadOnlyList<RecallSource> All { get; } = [Canada, UnitedStates];

    internal Uri? NoticeUri(string? link)
    {
        if (!Uri.TryCreate(Feed, link, out var uri) || uri.Scheme is not ("http" or "https") || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || !uri.Host.Equals(Feed.Host, StringComparison.OrdinalIgnoreCase) ||
            !uri.AbsolutePath.StartsWith(NoticePath, StringComparison.Ordinal) ||
            uri.AbsolutePath.Length <= NoticePath.Length) return null;
        // The FDA feed still publishes HTTP links to the same notices on its HTTPS site.
        return new UriBuilder(Uri.UriSchemeHttps, Feed.Host) { Path = uri.AbsolutePath }.Uri;
    }
}

internal sealed record RecallItem(string Title, string Url, DateOnly? Published);

internal sealed record RecalledPackage(string Barcode, string Product, string Details, string[] LotCodes, bool ProductListed = true);

internal sealed record RecallNotice(RecallItem Item, string Distribution, RecalledPackage[] Packages, bool Current = true);

internal static class RecallNoticeReader
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string BarcodeLabel = @"(?:UPC(?:\s+(?:codes?|numbers?|no\.?))?|GTIN|barcodes?)";
    private const string LotLabel = @"(?:lot|batch)(?:\s+(?:codes?|numbers?(?:\(s\))?|no\.?))?s?";
    private static readonly Regex BarcodeHeading = new($@"^{BarcodeLabel}(?:\s+\([^)]*\))?$", IgnoreCase);
    private static readonly Regex LotHeading = new($@"^{LotLabel}(?:\s+\([^)]*\))?$", IgnoreCase);
    private static readonly Regex LabeledBarcode = new($@"\b{BarcodeLabel}\s*[:#=]?\s*([0-9](?:[ -]?[0-9]){{7,13}})(?![0-9]|[ -][0-9])", IgnoreCase);
    private static readonly Regex BarcodeField = new($@"^{BarcodeLabel}\s*[:#]\s*(.+)$", IgnoreCase);
    private static readonly Regex LotField = new($@"^{LotLabel}(?:(?:\s*[:#]\s*)|\s+)(.+)$", IgnoreCase);
    private static readonly Regex LotCode = new(@"^[A-Z0-9]+(?:[-._][A-Z0-9]+)*$", IgnoreCase);
    private static readonly Regex DateOrRange = new(@"^(?:[0-9]+(?:[-.][0-9]+)+|[A-Z]*[0-9]+-[A-Z]*[0-9]+)$", IgnoreCase);

    internal static RecallItem[] ReadFeed(RecallSource source, string xml)
    {
        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var channel = XDocument.Load(reader).Root?.Element("channel") ?? throw new InvalidDataException("Expected a recall RSS feed.");
        var items = channel.Elements("item").ToArray();
        var notices = items.Select(item => (Item: item, Uri: source.NoticeUri((string?)item.Element("link"))))
            .Where(entry => entry.Uri is not null)
            .Select(entry => new RecallItem(Clean((string?)entry.Item.Element("title")), entry.Uri!.AbsoluteUri,
                Published((string?)entry.Item.Element("pubDate"))))
            .DistinctBy(item => item.Url).ToArray();
        if (items.Length > 0 && notices.Length == 0) throw new InvalidDataException("The feed contained no recognizable notice links.");
        return notices;
    }

    internal static RecallNotice ReadNotice(RecallSource source, RecallItem item, string html)
    {
        var page = new HtmlDocument { OptionMaxNestedChildNodes = 100 };
        page.LoadHtml(html);
        var main = page.DocumentNode.SelectSingleNode("//main") ?? throw new InvalidDataException("Expected an official recall notice.");
        return source.Market == RecallMarket.Canada ? ReadCanadianNotice(item, main) : ReadFdaNotice(item, main);
    }

    private static RecallNotice ReadCanadianNotice(RecallItem item, HtmlNode main)
    {
        if (main.SelectSingleNode(".//*[@id='issue']") is null)
            throw new InvalidDataException("Expected the Canadian recall summary.");

        var region = main.Descendants("div").FirstOrDefault(node => node.HasClass("field--name-field-distribution-region"));
        string distribution = region is null ? "" : string.Join(", ", region.ChildNodes
            .Where(node => node.HasClass("field--item")).Select(Text));
        return new(item, distribution, main.Descendants("table").SelectMany(ReadTable).ToArray());
    }

    private static RecallNotice ReadFdaNotice(RecallItem item, HtmlNode main)
    {
        var announcement = main.SelectSingleNode(".//*[@id='recall-announcement']") ??
            throw new InvalidDataException("Expected the FDA company announcement.");
        if (main.Descendants("p").Any(node => Text(node).Contains("FDA has terminated this recall", StringComparison.OrdinalIgnoreCase)))
            return new(item, "", []);

        var blocks = announcement.SelectNodes("following-sibling::*")?.TakeWhile(node =>
            node.Name != "h2" && !node.Descendants("h2").Any()).ToArray() ?? [];
        var tables = blocks.SelectMany(node => node.DescendantsAndSelf("table")).SelectMany(ReadTable).ToArray();
        var lines = blocks.SelectMany(node => node.DescendantsAndSelf().Where(child => child.Name is "p" or "li" &&
            !child.Ancestors("table").Any())).SelectMany(ReadLines).ToArray();
        string distribution = lines.FirstOrDefault(line => line.Length <= 420 &&
            Regex.IsMatch(line, @"\b(?:(?:was|were) (?:sold|distributed)|distributed to)\b", IgnoreCase)) ?? "";

        var fromProse = lines.SelectMany(line => LabeledBarcode.Matches(line)
                .Select(match => (Barcode: ProductIdentity.Gtin(match.Groups[1].Value), Line: line)))
            .Where(entry => entry.Barcode is not null).DistinctBy(entry => entry.Barcode).ToArray();
        var products = new List<RecalledPackage>(tables);
        foreach (var (barcode, line) in fromProse)
        {
            if (tables.Any(package => package.Barcode == barcode)) continue;
            // Free-form sentences can describe unaffected packages or more than one variant.
            // Only pair exact lots with an explicitly labelled, single-product details block.
            var details = tables.Length == 0 && fromProse.Length == 1 ? ReadFdaDetails(lines, barcode!) : null;
            products.Add(details ?? new(barcode!, "", line.Length <= 280 ? line : "See the notice for package and lot details.",
                [], ProductListed: false));
        }

        return new(item, distribution, products.ToArray());
    }

    private static RecalledPackage? ReadFdaDetails(string[] lines, string barcode)
    {
        int start = Array.FindIndex(lines, line => line.Equals("Product Details:", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return null;
        var fields = lines.Skip(start + 1).TakeWhile(line => Regex.IsMatch(line,
            $@"^(?:{BarcodeLabel}|{LotLabel}|Product Name|Package Size(?:/Type)?|Best (?:Before|By) Date(?:\(s\))?|Use By Date)\s*:",
            IgnoreCase)).ToArray();
        var names = fields.Where(line => line.StartsWith("Product Name:", StringComparison.OrdinalIgnoreCase)).ToArray();
        var barcodeFields = fields.Select(line => BarcodeField.Match(line)).Where(match => match.Success).ToArray();
        if (names.Length != 1 || barcodeFields.Length != 1 || ProductIdentity.Gtin(barcodeFields[0].Groups[1].Value) != barcode) return null;

        var lots = fields.Select(line => LotField.Match(line)).Where(match => match.Success).ToArray();
        return new(barcode, names[0]["Product Name:".Length..].Trim(), string.Join("\n", fields.Skip(1)),
            lots.Length == 1 ? ExactLots(lots[0].Groups[1].Value) : []);
    }

    private static IEnumerable<RecalledPackage> ReadTable(HtmlNode table)
    {
        var rows = table.Descendants("tr").Where(row => row.Ancestors("table").First() == table).ToArray();
        int headerIndex = Array.FindIndex(rows, row => Cells(row).Any(cell => BarcodeHeading.IsMatch(Text(cell))));
        if (headerIndex < 0) yield break;
        var headers = Cells(rows[headerIndex]);
        if (headers.Any(SpansCells)) yield break;
        var labels = headers.Select(Text).ToArray();
        var barcodeColumns = Enumerable.Range(0, labels.Length).Where(index => BarcodeHeading.IsMatch(labels[index])).ToArray();
        if (barcodeColumns.Length != 1) yield break;
        int barcodeColumn = barcodeColumns[0];

        for (int index = headerIndex + 1; index < rows.Length; index++)
        {
            var cells = Cells(rows[index]);
            if (cells.Length != headers.Length || cells.Any(SpansCells)) continue;
            var values = cells.Select(cell => string.Join("\n", ReadLines(cell))).ToArray();
            var variants = values[barcodeColumn].Split(['\n', ',', ';', '/'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(value => { var label = BarcodeField.Match(value); return ProductIdentity.Gtin(label.Success ? label.Groups[1].Value : value); })
                .ToArray();
            if (variants.Length == 0 || variants.Any(code => code is null)) continue;

            var product = new List<string>();
            var details = new List<string>();
            var lots = new List<string>();
            for (int column = 0; column < values.Length; column++)
            {
                if (column == barcodeColumn || values[column].Length == 0) continue;
                string label = labels[column];
                string value = values[column];
                if (label.Equals("Brand", StringComparison.OrdinalIgnoreCase) && value.Equals("None", StringComparison.OrdinalIgnoreCase)) continue;
                if (label.Equals("Brand", StringComparison.OrdinalIgnoreCase) || label.Equals("Flavor", StringComparison.OrdinalIgnoreCase) ||
                    label.Contains("product", StringComparison.OrdinalIgnoreCase) || label.Equals("Item description", StringComparison.OrdinalIgnoreCase))
                    product.Add(value);
                else
                    details.Add($"{label} · {value}");

                if (LotHeading.IsMatch(label)) lots.AddRange(ExactLots(value));
                else if (label.Equals("Code", StringComparison.OrdinalIgnoreCase) || label.Equals("Codes", StringComparison.OrdinalIgnoreCase))
                {
                    var fields = value.Split('\n').Select(line => LotField.Match(line)).Where(match => match.Success).ToArray();
                    if (fields.Length == 1) lots.AddRange(ExactLots(fields[0].Groups[1].Value));
                }
            }

            foreach (string? barcode in variants.Distinct())
                yield return new(barcode!, string.Join(" · ", product), string.Join("\n", details),
                    variants.Length == 1 ? lots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : []);
        }
    }

    private static string[] ExactLots(string value)
    {
        var parts = value.Split(['\n', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(part => part.Length > 40 || !LotCode.IsMatch(part) || !part.Any(char.IsAsciiDigit) || DateOrRange.IsMatch(part)))
            return [];
        return parts;
    }

    private static HtmlNode[] Cells(HtmlNode row) => row.ChildNodes.Where(node => node.Name is "th" or "td").ToArray();

    private static bool SpansCells(HtmlNode cell) => cell.GetAttributeValue("colspan", "1") != "1" || cell.GetAttributeValue("rowspan", "1") != "1";

    private static string Text(HtmlNode node) => Clean(node.InnerText);

    private static string Clean(string? text) => Regex.Replace(HtmlEntity.DeEntitize(text ?? ""), @"\s+", " ").Trim();

    private static string[] ReadLines(HtmlNode node)
    {
        var buffer = new StringBuilder();
        Append(node);
        return buffer.ToString().Split('\n').Select(Clean).Where(line => line.Length > 0).ToArray();

        void Append(HtmlNode current)
        {
            if (current.Name is "script" or "style") return;
            if (current is HtmlTextNode text)
            {
                buffer.Append(Regex.Replace(text.Text, @"\s+", " "));
                return;
            }
            bool block = current.Name is "br" or "p" or "div" or "li";
            if (block) buffer.Append('\n');
            foreach (var child in current.ChildNodes) Append(child);
            if (block) buffer.Append('\n');
        }
    }

    private static DateOnly? Published(string? timestamp)
    {
        if (timestamp is null) return null;
        if (timestamp.Length >= 10 && DateOnly.TryParseExact(timestamp[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var iso)) return iso;

        var date = Regex.Match(timestamp, @"^\w{3},\s+(\d{1,2} \w{3} \d{4})\s");
        return DateOnly.TryParseExact(date.Groups[1].Value, "d MMM yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var published) ? published : null;
    }
}
