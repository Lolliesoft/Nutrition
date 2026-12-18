using System.Globalization;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record LabelSearch
{
    private readonly string text;
    private readonly string[] words;
    internal string? Barcode { get; }
    internal int? FdcId { get; }
    internal bool InvalidCode { get; }
    internal bool IsCode => Barcode != null || FdcId.HasValue || InvalidCode;
    internal bool IncludeInAll => !InvalidCode && (IsCode || text.Count(char.IsLetterOrDigit) >= 3);

    internal LabelSearch(string query)
    {
        text = query.Trim();
        words = FoodCatalog.SearchWords(text);
        Barcode = GlobalTradeItemNumber.Normalize(text);
        if (Barcode != null) return;
        bool prefixed = text.StartsWith("FDC ", StringComparison.OrdinalIgnoreCase);
        var number = prefixed ? text[4..].Trim() : text;
        if ((prefixed || number.Length is >= 5 and <= 7) &&
            int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0)
            FdcId = id;
        else
            InvalidCode = prefixed || (text.Count(char.IsAsciiDigit) >= 8 &&
                text.All(c => char.IsAsciiDigit(c) || c == '-' || char.IsWhiteSpace(c)));
    }

    internal bool Matches(SavedProduct product) => !InvalidCode && (Barcode != null ? product.Barcode == Barcode
        : FdcId.HasValue ? product.Provenance.FdcId == FdcId
        : FoodCatalog.MatchesWords($"{product.Name} {product.Brand}", words));

    internal BrandedHit[] Find(BrandedCatalog catalog, CancellationToken token = default,
        IReadOnlySet<FoodFavorite>? displayed = null)
    {
        if (InvalidCode || text.Length < 2) return [];
        if (!IsCode) return catalog.Search(text, token);
        BrandedVersion[] labels = Barcode != null ? catalog.Barcode(Barcode, token)
            : catalog.ById(FdcId!.Value, token) is { } row ? [row] : [];
        return labels.Where(v => displayed?.Contains(v.Product.Favorite) != true)
            .GroupBy(v => (v.Product.Name, v.Product.Brand)).Select(group =>
        {
            var hit = new BrandedHit(group.Key.Name, group.Key.Brand ?? "", 0) { CodeMatches = group.ToArray() };
            hit.Labels.AddRange(group.Select(v => (v.Block, v.Row)));
            return hit;
        }).ToArray();
    }
}

internal sealed record LabelEdition(BrandedVersion Version, bool Saved)
{
    public string Action { get; init; } = "Open";
    private SavedProduct Product => Version.Product;
    public string Heading => (Saved ? "Saved · " : "") + Product.Provenance.Edition;
    public string Portion => $"{Product.Serving} · {Product.Energy}";
    public string Name => Product.Name;
    public string Detail => $"{Product.Barcode ?? "No barcode"} · FDC {Product.Key}";
    public string Macros => $"Protein {Nutrition.FormatGrams(Product.Nutrition.Protein)}  ·  Carbs {Nutrition.FormatGrams(Product.Nutrition.Carbs)}  ·  Fat {Nutrition.FormatGrams(Product.Nutrition.Fat)}";

    // One row per GTIN in the compact view. A missing barcode never implies
    // two different products are the same. The catalog puts active labels first.
    internal static LabelEdition[] Filter(IEnumerable<LabelEdition> labels, string? query, bool all)
    {
        var terms = FoodCatalog.SearchWords(query ?? "");
        var matches = terms.Length == 0 ? labels : labels.Where(item =>
            FoodCatalog.MatchesWords($"{item.Name} {item.Product.Brand} {item.Detail} {item.Portion} {item.Heading}", terms));
        return (all ? matches : matches.DistinctBy(item => item.Product.Barcode ?? "FDC" + item.Product.Key)).ToArray();
    }
}

// The base portion for an ordinary food is 100 g. Packaged and custom
// foods retain their actual serving. Never infer mass from the label text.
internal sealed record FoodChoice
{
    internal CatalogFood? Catalog { get; }
    internal CustomFood? Custom { get; }
    internal SavedProduct? Product { get; }
    internal FoodFavorite Key { get; }
    internal string Name => Catalog?.Name ?? Custom?.Name ?? Product!.Name;
    internal string Serving => Custom?.Serving ?? Product?.Serving ?? "100 g";
    internal string Source => Catalog is { } food ? food.Source.Label() : Product is { } label
        ? string.Join(" · ", new[] { label.Brand, label.SourceName,
            label.Provenance.FdcId is int id ? $"FDC {id}" : null }.OfType<string>()) : "Custom Foods";
    internal Nutrition Basis => Catalog?.Per100Grams ?? Custom?.PerServing ?? Product!.Nutrition;
    private double? Grams => Catalog != null ? 100 : Basis.Details.ServingMeasurements?.Weight;
    private double? Volume => ServingMeasurements.PositiveAmount(Product?.Provenance.MillilitresPerServing);
    internal string? Unit => Grams.HasValue ? "g" : Volume.HasValue ? "mL" : null;
    internal double? Size => Grams ?? Volume;
    internal FoodChoice(CatalogFood food) => (Catalog, Key) = (food, FoodFavorite.ForCatalog(food.Id));
    internal FoodChoice(CustomFood food) => (Custom, Key) = (food, FoodFavorite.ForCustom(food.Id));
    internal FoodChoice(SavedProduct product) => (Product, Key) = (product, product.Favorite);

    internal string? CommonUnit(FoodChoice other) => Unit == other.Unit ? Unit : null;
    internal Nutrition PerHundred() => Size is double size ? Basis.Scale(100 / size)
        : throw new InvalidOperationException("Missing measurement for this serving.");
}
