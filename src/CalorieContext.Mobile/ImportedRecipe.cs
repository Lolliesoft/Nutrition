using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CalorieContext.Mobile;

internal sealed record RecipeReference(string Link, string? Directions)
{
    internal bool IsValid => Link is { Length: > 0 and <= 4096 } && Uri.TryCreate(Link, UriKind.Absolute, out var uri) &&
        RecipeLinkClient.IsAllowed(uri) && Directions is null or { Length: <= 24000 };
}

internal sealed record ImportedRecipe(string Name, double? Servings, IReadOnlyList<ImportedLine> Lines, RecipeReference? Source)
{
    internal const int MaxLines = 80;
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Script = new(@"<script\b[^>]{0,4096}>", IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex Tags = new(@"<[^>]{1,500}>", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex Yield = new(@"^(?:serves?\s*)?(\d+(?:\.\d+)?)(?:\s+(?:servings?|people|portions?))?$",
        IgnoreCase, TimeSpan.FromMilliseconds(250));

    internal static ImportedRecipe FromLines(string name, double? servings, string ingredients, RecipeReference? source = null)
    {
        var lines = ingredients.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length is 0 or > MaxLines || lines.Any(s => s.Length > 500))
            throw new InvalidDataException($"Use 1–{MaxLines} ingredients, one per line, with up to 500 characters each.");
        return new(name.Trim(), servings, lines.Select(ImportedLine.Parse).ToArray(), source);
    }

    internal static ImportedRecipe FromHtml(string html, Uri url)
    {
        if (!RecipeLinkClient.IsAllowed(url)) throw new InvalidDataException("Choose a public recipe link.");
        // Skip unrelated structured data, including broken blocks preceding the recipe.
        for (var tag = Script.Match(html); tag.Success; )
        {
            int start = tag.Index + tag.Length;
            int end = html.IndexOf("</script", start, StringComparison.OrdinalIgnoreCase);
            if (end < 0) break;
            if (tag.Value.Contains("application/ld+json", StringComparison.OrdinalIgnoreCase))
            {
                var json = html[start..end].Trim().TrimStart('\uFEFF');
                if (json.StartsWith("<!--") && json.EndsWith("-->")) json = json[4..^3];
                try
                {
                    using var document = JsonDocument.Parse(json, new JsonDocumentOptions
                    {
                        AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 48
                    });
                    foreach (var node in Recipes(document.RootElement))
                    {
                        var ingredients = Texts(Field(node, "recipeIngredient")).Select(Clean)
                            .Where(line => line.Length > 0).Take(MaxLines + 1).ToArray();
                        if (ingredients.Length == 0) continue;
                        var title = Clean(Texts(Field(node, "name")).FirstOrDefault() ?? "");
                        if (title.Length > Recipe.MaxNameLength) title = title[..Recipe.MaxNameLength];
                        var yieldText = Clean(Texts(Field(node, "recipeYield")).FirstOrDefault() ?? "");
                        var count = Yield.Match(yieldText);
                        double? servings = count.Success && double.TryParse(count.Groups[1].Value, NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 10000 ? n : null;
                        var directions = string.Join("\n\n", Texts(Field(node, "recipeInstructions"))
                            .Select(Clean).Where(s => s.Length > 0));
                        var reference = new RecipeReference(url.GetLeftPart(UriPartial.Query),
                            directions.Length is > 0 and <= 24000 ? directions : null);
                        return FromLines(title, servings, string.Join("\n", ingredients), reference);
                    }
                }
                catch (JsonException) { }
            }
            tag = Script.Match(html, end + 8);
        }
        throw new InvalidDataException("No readable recipe found. Try the full recipe page or paste the ingredients below.");
    }

    private static string Clean(string text) =>
        Spaces.Replace(WebUtility.HtmlDecode(Tags.Replace(text, " ")), " ").Trim();

    private static JsonElement Field(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var field) ? field : default;

    private static IEnumerable<JsonElement> Recipes(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (Texts(Field(node, "@type")).Any(value =>
                string.Equals(value.TrimEnd('/').Split('/')[^1], "Recipe", StringComparison.OrdinalIgnoreCase)))
                yield return node;
            foreach (string property in new[] { "@graph", "mainEntity", "itemListElement", "item" })
                foreach (var recipe in Recipes(Field(node, property))) yield return recipe;
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray())
                foreach (var recipe in Recipes(item)) yield return recipe;
    }

    private static IEnumerable<string> Texts(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in value.EnumerateArray())
                foreach (var text in Texts(child)) yield return text;
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            var part = Field(value, "itemListElement");
            if (part.ValueKind == JsonValueKind.Undefined) part = Field(value, "text");
            if (part.ValueKind == JsonValueKind.Undefined) part = Field(value, "name");
            foreach (var text in Texts(part)) yield return text;
        }
        else if (value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            yield return value.ToString();
    }
}

internal sealed record ImportedLine(string Original, string Query, double? Quantity, string Unit)
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private static readonly Regex Measure = new(
        @"^(?:(?<whole>\d+)[\s-]+)?(?<number>\d+\s*/\s*\d+|\d+(?:\.\d+)?|\.\d+)\s*(?<unit>kilograms?|kg|grams?|g|pounds?|lbs?|ounces?|oz|fl\.?\s*oz|fluid ounces?|cups?|tablespoons?|tbsps?|tbs|teaspoons?|tsps?|ml|millilit(?:er|re)s?|lit(?:er|re)s?|l|cloves?|slices?|pieces?|cans?|packages?|large|medium|small)?\b\.?\s*(?:of\s+)?",
        Options, Timeout);
    private static readonly Regex Preparation = new(
        @"\b(?:chopped|diced|minced|sliced|grated|shredded|mashed|crushed|peeled|seeded|trimmed|rinsed|divided|softened|melted|drained|packed|sifted|cubed|beaten)\b",
        Options, Timeout);
    private static readonly Regex Qualifiers = new(
        @"\b(?:finely|roughly|coarsely|thinly|freshly|lightly|loosely|tightly|heaping|level|to taste|as needed|for garnish)\b",
        Options, Timeout);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.None, Timeout);
    private static readonly Regex InParentheses = new(@"\([^)]*\)", RegexOptions.None, Timeout);
    private static readonly Regex Range = new(@"^(?:[-–—/]|to\s+\d)", Options, Timeout);
    internal string MatchKey => Whitespace.Replace(Query.Trim(), " ").ToLowerInvariant();

    private static string NormalizeMeasure(string text) =>
        text.Trim().TrimStart('•', '-', '*').Trim().Replace('⁄', '/')
            .Replace("½", " 1/2").Replace("¼", " 1/4").Replace("¾", " 3/4")
            .Replace("⅓", " 1/3").Replace("⅔", " 2/3").Replace("⅛", " 1/8")
            .Replace("⅜", " 3/8").Replace("⅝", " 5/8").Replace("⅞", " 7/8")
            .Replace("⅕", " 1/5").Replace("⅖", " 2/5").Replace("⅗", " 3/5").Replace("⅘", " 4/5").Trim();

    internal static ImportedLine Parse(string text)
    {
        string value = NormalizeMeasure(text);
        var match = Measure.Match(value);
        var rest = value[match.Length..];
        // Keep preparation in the original line for review and portion selection.
        // Do not strip distinctions such as cooked, raw, dried, ground or unsalted.
        var words = InParentheses.Replace(rest, " ").Split(',')[0];
        var query = Whitespace.Replace(Preparation.Replace(Qualifiers.Replace(words, " "), " "), " ").Trim();
        if (query.Length == 0) query = words.Trim().Length > 0 ? words.Trim() : text;
        if (!match.Success || Range.IsMatch(rest)) return new(text, query, null, "");
        var parts = match.Groups["number"].Value.Split('/');
        if (!double.TryParse(parts[0].Trim(), CultureInfo.InvariantCulture, out var count)) return new(text, query, null, "");
        if (parts.Length == 2)
        {
            if (!double.TryParse(parts[1].Trim(), CultureInfo.InvariantCulture, out var denominator) || denominator <= 0)
                return new(text, query, null, "");
            count /= denominator;
        }
        if (match.Groups["whole"].Success)
        {
            if (parts.Length != 2 || !double.TryParse(match.Groups["whole"].Value, CultureInfo.InvariantCulture, out var whole))
                return new(text, query, null, "");
            count += whole;
        }
        string unit = match.Groups["unit"].Value.ToLowerInvariant().TrimEnd('s') switch
        {
            "kilogram" => "kg", "gram" => "g", "pound" => "lb", "ounce" => "oz",
            "milliliter" or "millilitre" => "ml", "liter" or "litre" => "l",
            "teaspoon" => "tsp", "tablespoon" or "tb" => "tbsp",
            var fluid when fluid.StartsWith("fl", StringComparison.Ordinal) => "fl oz",
            var other => other
        };
        return new(text, query, count is > 0 and <= 100000 ? count : null, unit);
    }

    internal double? Grams(CatalogFood? food)
    {
        if (Quantity is not double count) return null;
        double? grams = Unit switch
        {
            "kg" => count * 1000, "g" => count, "lb" => count * 453.59237, "oz" => count * 28.349523125,
            _ => food is null ? null : FromPortions(food, count)
        };
        return grams is >= 0.001 and <= 100000 ? Math.Round(grams.Value, 3) : null;
    }

    private double? FromPortions(CatalogFood food, double count)
    {
        if (Unit is "" or "can" or "package") return null;
        int best = 0;
        double? weight = null;
        var prep = Preparation.Matches(Original).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var portion in food.Portions)
        {
            if (portion.Name.Length is 0 or > 200 || portion.Grams <= 0) continue;
            var measure = Parse(portion.Name);
            if (measure.Quantity is not double basis || MeasureRatio(Unit, measure.Unit) is not double ratio) continue;
            // A qualified cup (for example "1 cup, chopped") is usable only when
            // the recipe specifies the same preparation. Never infer a density.
            string suffix = Measure.Replace(NormalizeMeasure(portion.Name), "", 1).Trim(' ', ',', '(', ')');
            if (suffix != "" && !prep.Contains(suffix)) continue;
            int rank = (suffix == "" ? 0 : 4) + (measure.Unit == Unit ? 2 : 1);
            if (rank < best) continue;
            double candidate = Math.Round(count * ratio * portion.Grams / basis, 3);
            if (rank > best) weight = candidate;
            else if (candidate != weight) weight = null;
            best = rank;
        }
        return weight;
    }

    private static double? MeasureRatio(string from, string to)
    {
        if (from == to) return 1;
        if (from == "ml" && to == "l") return .001;
        if (from == "l" && to == "ml") return 1000;
        // US household measures. Only compare like volumes for this specific food.
        static double? Teaspoons(string unit) => unit switch
        {
            "cup" => 48, "fl oz" => 6, "tbsp" => 3, "tsp" => 1, _ => null
        };
        return Teaspoons(from) / Teaspoons(to);
    }
}
