using System.Text.RegularExpressions;

namespace CalorieContext.Mobile;

internal sealed record RecipeShare(string Link, string Ingredients, string? Hint = null)
{
    internal const int MaxText = ImportedRecipe.MaxLines * 502;
    private static readonly Regex LinkPattern = new(@"https?://[^\s<>""“”]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    internal static RecipeShare Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxText)
            return new("", "", "Share a recipe link or up to 80 ingredient lines.");
        Match match;
        try { match = LinkPattern.Match(text); }
        catch (RegexMatchTimeoutException) { return new("", "", "Paste the recipe link or ingredients below."); }
        if (!match.Success) return new("", text.Trim());
        string link = match.Value.TrimEnd('.', ',', ';', '!', '\'', '’', ']');
        if (link.EndsWith(')') && link.Count(c => c == '(') < link.Count(c => c == ')')) link = link[..^1];
        if (link.Length > 4096 || !Uri.TryCreate(link, UriKind.Absolute, out var uri) || !RecipeLinkClient.IsAllowed(uri))
            return new("", "", "Use a public HTTPS recipe link or paste the ingredients below.");
        return new(link, "", "Check the website address and tap Import from link.");
    }

    // Retain recipe identifiers in the query string, even on sites that use one path for every recipe.
    internal static string? SourceKey(string? link)
    {
        if (!Uri.TryCreate(link?.Trim(), UriKind.Absolute, out var uri) || !RecipeLinkClient.IsAllowed(uri)) return null;
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part =>
            {
                string key = part.Split('=')[0].ToLowerInvariant();
                return !key.StartsWith("utm_", StringComparison.Ordinal) &&
                    key is not ("fbclid" or "gclid" or "msclkid" or "mc_eid" or "mc_cid");
            }).Order(StringComparer.Ordinal);
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "?" + string.Join("&", query);
    }
}

internal sealed record RecipeDraftLine(string Text, RecipeIngredient? Confirmed, bool Skipped, int? SuggestionId);

internal sealed record RecipeImportDraft(string Id, string Name, string Servings, RecipeReference? Source,
    RecipeDraftLine[] Lines, string Link = "", string Pasted = "", RecipeIngredient[]? Edited = null, string CookedWeight = "",
    RecipeInfo? Info = null, RecipePhoto? Photo = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Title => !string.IsNullOrWhiteSpace(Name) ? Name :
        (Source?.Link ?? Link) is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? uri.IdnHost : Lines.FirstOrDefault()?.Text ?? Pasted.Split('\n')[0].Trim();
    [System.Text.Json.Serialization.JsonIgnore]
    public string Progress => Edited is not null ? $"Final review · {Edited.Length} {(Edited.Length == 1 ? "ingredient" : "ingredients")}" :
        Lines.Length == 0 ? "Ready to import" :
        $"{Lines.Count(item => item.Confirmed is not null && !item.Skipped)} confirmed · " +
        $"{Lines.Count(item => item.Confirmed is null && !item.Skipped)} to review · {Lines.Count(item => item.Skipped)} skipped";

    internal bool IsValid => Guid.TryParseExact(Id, "N", out _) && Name is { Length: <= Recipe.MaxNameLength }
        && Servings is { Length: <= 64 } && CookedWeight is { Length: <= 64 }
        && Pasted is { Length: <= RecipeShare.MaxText } && Link is { Length: <= 4096 }
        && (Link.Length == 0 || RecipeShare.SourceKey(Link) is not null)
        && (Source is null || Source.IsValid)
        && (Info is null || Info.IsValid) && (Photo is null || Photo.IsValid)
        && Lines is { Length: <= ImportedRecipe.MaxLines }
        && (Lines.Length > 0 || !string.IsNullOrWhiteSpace(Pasted) || Link.Length > 0)
        && Lines.All(row => row is not null && !string.IsNullOrWhiteSpace(row.Text) && row.Text.Length <= 500
            && row.SuggestionId is not <= 0 && (row.Confirmed is null || ValidIngredient(row.Confirmed)))
        && (Edited is null || (Lines.Length > 0 && Edited.All(ValidIngredient)));

    private static bool ValidIngredient(RecipeIngredient? item) =>
        item is { IsValid: true } && Enum.IsDefined(item.Unit)
        && (item.Nutrition.Calories is null or >= 0) && item.Nutrition.Calories is not double.PositiveInfinity
        && RecipeCoverage.Facts.All(fact => fact.Read(item.Nutrition) is not double n || (double.IsFinite(n) && n >= 0));
}

internal sealed record RecipeMatches(bool Remember, Dictionary<string, int> Foods)
{
    internal const int Limit = 500;
    internal static RecipeMatches Empty => new(false, new());
    internal bool IsValid => Foods is { Count: <= Limit } && (Remember || Foods.Count == 0) &&
        Foods.All(pair => pair.Key.Length is > 0 and <= 500 && pair.Value > 0);

    internal async Task<(CatalogFood? Food, bool Remembered)> SuggestAsync(ImportedLine line, FoodCatalog catalog)
    {
        if (Remember && Foods.TryGetValue(line.MatchKey, out int id) &&
            await catalog.GetAsync(id).ConfigureAwait(false) is { } known) return (known, true);
        if (!line.Query.Any(char.IsLetter)) return default;
        var results = await catalog.SearchAsync(line.Query).ConfigureAwait(false);
        return (results.Take(8).FirstOrDefault(food => line.Grams(food) is > 0) ?? results.FirstOrDefault(), false);
    }

    internal RecipeMatches Learn(RecipeImportDraft draft, Recipe recipe)
    {
        if (!Remember) return this;
        var foods = new Dictionary<string, int>(Foods);
        foreach (var row in draft.Lines)
        {
            if (row.Skipped || row.Confirmed?.FoodId is not > 0 ||
                !recipe.Ingredients.Any(item => item.FoodId == row.Confirmed.FoodId)) continue;
            var key = ImportedLine.Parse(row.Text).MatchKey;
            if (key.Length == 0) continue;
            foods[key] = row.Confirmed.FoodId.Value;
        }
        return new(true, foods.TakeLast(Limit).ToDictionary());
    }
}

internal static class RecipeCoverage
{
    internal static readonly NutritionFact[] Facts = [.. NutritionFact.Main, .. NutritionFact.VitaminsAndMinerals];

    internal static string? Describe(IReadOnlyList<RecipeIngredient> ingredients, int skipped)
    {
        var messages = new List<string>();
        if (skipped > 0) messages.Add(skipped == 1 ? "1 skipped line is excluded." : $"{skipped} skipped lines are excluded.");
        if (ingredients.Count == 0) return messages.Count == 0 ? null : string.Join(" ", messages);
        var missing = new List<string>();
        if (ingredients.Any(item => item.Nutrition.Calories is null)) missing.Add("Calories");
        missing.AddRange(Facts.Where(fact => ingredients.Any(item => fact.Read(item.Nutrition) is null)).Select(fact => fact.Name));
        if (missing.Count > 0)
        {
            string names = string.Join(", ", missing.Take(4));
            if (missing.Count > 4) names += $" and {missing.Count - 4} more";
            messages.Add($"Missing values for {names}. A dash means the batch total is unknown.");
        }
        return messages.Count == 0 ? null : string.Join(" ", messages);
    }

    internal static string? Missing(RecipeIngredient item)
    {
        string[] macros = new[] { ("calories", item.Nutrition.Calories), ("protein", item.Nutrition.Protein),
            ("carbs", item.Nutrition.Carbs), ("fat", item.Nutrition.Fat) }
            .Where(p => p.Item2 is null).Select(p => p.Item1).ToArray();
        int other = Facts.Count(f => f.Read(item.Nutrition) is null) -
            macros.Count(s => s != "calories");
        if (macros.Length == 0 && other == 0) return null;
        var parts = macros.ToList();
        if (other > 0) parts.Add($"{other} nutrient {(other == 1 ? "value" : "values")}");
        return "Missing " + string.Join(", ", parts);
    }
}
