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
    private static readonly Regex Measure = new(
        @"^(?:(?<whole>\d+)[\s-]+)?(?<number>\d+\s*/\s*\d+|\d+(?:\.\d+)?|\.\d+)\s*(?<unit>kilograms?|kg|grams?|g|pounds?|lbs?|ounces?|oz|cups?|tablespoons?|tbsps?|teaspoons?|tsps?|ml|millilit(?:er|re)s?|lit(?:er|re)s?|l|cloves?|slices?|pieces?|cans?|packages?|large|medium|small)?\b\.?\s*(?:of\s+)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));

    internal static ImportedLine Parse(string text)
    {
        string value = text.Trim().TrimStart('•', '-', '*').Trim()
            .Replace("½", " 1/2").Replace("¼", " 1/4").Replace("¾", " 3/4")
            .Replace("⅓", " 1/3").Replace("⅔", " 2/3").Replace("⅛", " 1/8")
            .Replace("⅜", " 3/8").Replace("⅝", " 5/8").Replace("⅞", " 7/8").Trim();
        var match = Measure.Match(value);
        var rest = value[match.Length..];
        var query = rest.Split(',', '(')[0].Trim();
        if (query.Length == 0) query = text;
        if (!match.Success || rest.StartsWith('-') || rest.StartsWith('–') || rest.StartsWith("to ", StringComparison.OrdinalIgnoreCase))
            return new(text, query, null, "");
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
            "teaspoon" => "tsp", "tablespoon" => "tbsp", var other => other
        };
        return new(text, query, count is > 0 and <= 100000 ? count : null, unit);
    }

    internal double? Grams(CatalogFood? food)
    {
        if (Quantity is not double count) return null;
        double? grams = Unit switch
        {
            "kg" => count * 1000, "g" => count, "lb" => count * 453.59237, "oz" => count * 28.349523125,
            _ => null
        };
        // Never assume that a volume or count is a weight. Only exact, food-specific measures qualify.
        if (grams is null && food is not null && Unit is "cup" or "tbsp" or "tsp" or "ml" or "l" or "clove" or "slice" or "piece" or "large" or "medium" or "small")
        {
            var measures = food.Portions.Where(p => p.Name.Equals($"1 {Unit}", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Grams).Distinct().ToArray();
            if (measures.Length == 1) grams = count * measures[0];
        }
        return grams is >= 0.001 and <= 100000 ? Math.Round(grams.Value, 3) : null;
    }
}
