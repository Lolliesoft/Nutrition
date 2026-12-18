using System.Globalization;
using System.Text;

namespace CalorieContext.Mobile;

internal enum CatalogSource { UsdaSrLegacy, UsdaFndds, CanadianNutrientFile, UsdaFoundation }

internal static class CatalogSources
{
    internal const int CanadianIdBase = 1_000_000_000;

    internal static string Label(this CatalogSource source) => source switch
    {
        CatalogSource.UsdaFndds => "USDA · FNDDS 2021–2023",
        CatalogSource.CanadianNutrientFile => "Health Canada · CNF 2026",
        CatalogSource.UsdaFoundation => "USDA · Foundation Foods",
        _ => DiaryEntry.UsdaSource
    };
}

internal sealed record CatalogPortion(string Name, double Grams)
{
    internal string Label => $"{Name} · {Grams:G} g";
}

internal sealed record CatalogFood(int Id, string Name, Nutrition Per100Grams)
{
    internal CatalogSource Source => Per100Grams.Details.CatalogSource ?? CatalogSource.UsdaSrLegacy;
    internal IReadOnlyList<CatalogPortion> Portions { get; init; } = [];
}

internal sealed class FoodCatalog(Func<string, Task<Stream>> openAsset)
{
    private const int ResultLimit = 60;

    private static readonly int[] SuggestedFoodIds = [171688, 173944, 173424, 168878];
    private readonly Lazy<Task<CatalogData>> foods = new(() => Task.Run(() => LoadAsync(openAsset)));

    private sealed record CatalogData(Dictionary<int, CatalogFood> Foods, (CatalogFood Food, string[] Words)[] SearchIndex);

    internal async Task<CatalogFood?> GetAsync(int id) => (await foods.Value).Foods.GetValueOrDefault(id);

    internal async Task<IReadOnlyList<CatalogFood>> GetByIdsAsync(IReadOnlySet<int> ids) =>
        ids.Count == 0 ? [] : (await foods.Value).Foods.Values.Where(food => ids.Contains(food.Id)).ToArray();

    internal async Task<IReadOnlyList<CatalogFood>> SearchAsync(string query, CatalogSource? source = null)
    {
        var catalog = await foods.Value.ConfigureAwait(false);
        var words = CatalogWords(query);
        if (words.Length == 0)
            return source is null or CatalogSource.UsdaSrLegacy
                ? catalog.Foods.Values.Where(food => SuggestedFoodIds.Contains(food.Id)).ToArray()
                : catalog.Foods.Values.Where(food => food.Source == source)
                    .OrderBy(food => food.Name, StringComparer.OrdinalIgnoreCase).Take(12).ToArray();

        var alternateWords = words.Select(AlternateFoodWord).ToArray();
        return await Task.Run(() => catalog.SearchIndex
            .Where(entry => source is null || entry.Food.Source == source)
            .Select(entry => (entry.Food, Rank: RankMatch(words, alternateWords, entry.Words)))
            .Where(entry => entry.Rank.HasValue)
            .OrderByDescending(entry => entry.Rank)
            .ThenBy(entry => entry.Food.Name.Length)
            .ThenBy(entry => entry.Food.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Food.Id)
            .Take(ResultLimit)
            .Select(entry => entry.Food)
            .ToArray()).ConfigureAwait(false);
    }

    private static (bool WholeWords, bool WholeName, bool LeadingPhrase, int FirstPosition, int Span, int Brevity)?
        RankMatch(string[] query, string?[] alternatives, string[] name)
    {
        int first = name.Length;
        int last = 0;
        bool wholeWords = true;
        for (int i = 0; i < query.Length; i++)
        {
            string term = query[i];
            int index = Array.IndexOf(name, term);
            if (index < 0 && alternatives[i] is string alternate)
                index = Array.IndexOf(name, alternate);
            // The trailing search word may be an unfinished prefix.
            if (index < 0 && i == query.Length - 1)
            {
                index = Array.FindIndex(name, word => word.StartsWith(term, StringComparison.Ordinal));
                wholeWords = false;
            }
            if (index < 0)
                return null;
            first = Math.Min(first, index);
            last = Math.Max(last, index);
        }

        bool wholeName = wholeWords && name.Length == query.Length && name.All(word => query.Contains(word) || alternatives.Contains(word));
        return (wholeWords, wholeName, name.AsSpan().StartsWith(query), -first, first - last, -name.Length);
    }

    internal static string[] CatalogWords(string text)
    {
        var normalized = new StringBuilder(text.Length);
        Span<char> buffer = stackalloc char[2];
        foreach (var rune in text.Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.NonSpacingMark)
                continue;
            if (Rune.IsLetterOrDigit(rune))
            {
                int written = Rune.ToLowerInvariant(rune).EncodeToUtf16(buffer);
                normalized.Append(buffer[..written]);
            }
            else
                normalized.Append(' ');
        }

        return normalized.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(FoodWord).ToArray();
    }

    private static string FoodWord(string word)
    {
        word = word switch
        {
            "yogourt" or "yogourts" => "yogurt",
            "fibre" or "fibres" => "fiber",
            "flavour" => "flavor",
            "flavoured" => "flavored",
            "savoury" => "savory",
            "litre" or "litres" => "liter",
            _ => word
        };
        return word.Length > 3 && word.EndsWith('s')
            && !word.EndsWith("ss", StringComparison.Ordinal) && !word.EndsWith("us", StringComparison.Ordinal)
            && !word.EndsWith("is", StringComparison.Ordinal) ? word[..^1] : word;
    }

    private static string? AlternateFoodWord(string word) => word.Length > 4 && word.EndsWith("ie", StringComparison.Ordinal)
        ? word[..^2] + "y" : word.Length > 3 && word.EndsWith('y') ? word[..^1] + "ie" : null;

    internal static string[] SearchWords(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    internal static bool MatchesWords(string name, IEnumerable<string> words)
    {
        // Preserve substring searches and also accept the same accents, spelling
        // variants and reordered terms as the catalog in personal food lists.
        if (words.All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))) return true;
        var query = CatalogWords(string.Join(" ", words));
        if (query.Length == 0) return false;
        var candidates = CatalogWords(name);
        return query.All(q => candidates.Any(c => c.StartsWith(q, StringComparison.Ordinal)
            || c == AlternateFoodWord(q)));
    }

    private static async Task<CatalogData> LoadAsync(Func<string, Task<Stream>> open)
    {
        var catalog = await ReadLegacyAsync(open).ConfigureAwait(false);
        await AddSourceAsync(catalog, open, "usda-fndds", CatalogSource.UsdaFndds).ConfigureAwait(false);
        await AddSourceAsync(catalog, open, "health-canada-cnf", CatalogSource.CanadianNutrientFile).ConfigureAwait(false);
        await AddSourceAsync(catalog, open, "usda-foundation", CatalogSource.UsdaFoundation).ConfigureAwait(false);
        return new(catalog, catalog.Values.Select(food => (food, CatalogWords(food.Name))).ToArray());
    }

    private static async Task<Dictionary<int, CatalogFood>> ReadLegacyAsync(Func<string, Task<Stream>> open)
    {
        var facts = await LoadNutritionDetailsAsync(open).ConfigureAwait(false);
        var evidence = await LoadEvidenceAsync(open).ConfigureAwait(false);
        await using var stream = await open("usda-sr-legacy.tsv").ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        await reader.ReadLineAsync().ConfigureAwait(false);
        var catalog = new Dictionary<int, CatalogFood>();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } row)
        {
            var fields = row.Split('\t');
            int id = int.Parse(fields[0], CultureInfo.InvariantCulture);
            var (category, drink) = evidence.GetValueOrDefault(id);
            var nutrition = new Nutrition(double.Parse(fields[2], CultureInfo.InvariantCulture),
                ParseAmount(fields[3]), ParseAmount(fields[4]), ParseAmount(fields[5]))
            {
                Details = facts.GetValueOrDefault(id) with { CatalogCategory = category, CatalogDrink = drink }
            };
            catalog.Add(id, new CatalogFood(id, fields[1], nutrition));
        }
        return catalog;
    }

    private static async Task AddSourceAsync(Dictionary<int, CatalogFood> catalog, Func<string, Task<Stream>> open,
        string asset, CatalogSource source)
    {
        var portions = new Dictionary<int, List<CatalogPortion>>();
        await using (var stream = await open($"{asset}-portions.tsv").ConfigureAwait(false))
        using (var reader = new StreamReader(stream))
        {
            await reader.ReadLineAsync().ConfigureAwait(false);
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } row)
            {
                var fields = row.Split('\t');
                int id = int.Parse(fields[0], CultureInfo.InvariantCulture);
                if (!portions.TryGetValue(id, out var list))
                    portions.Add(id, list = []);
                list.Add(new(fields[1], double.Parse(fields[2], CultureInfo.InvariantCulture)));
            }
        }

        await using var foodsStream = await open($"{asset}.tsv").ConfigureAwait(false);
        using var foodsReader = new StreamReader(foodsStream);
        await foodsReader.ReadLineAsync().ConfigureAwait(false);
        while (await foodsReader.ReadLineAsync().ConfigureAwait(false) is { } row)
        {
            var fields = row.Split('\t');
            int sourceId = int.Parse(fields[0], CultureInfo.InvariantCulture);
            // Canadian food codes have a separate ID range from FoodData Central's IDs.
            int id = source == CatalogSource.CanadianNutrientFile ? checked(CatalogSources.CanadianIdBase + sourceId) : sourceId;
            var nutrition = new Nutrition(ParseAmount(fields[2]), ParseAmount(fields[3]), ParseAmount(fields[4]), ParseAmount(fields[5]))
            {
                Details = ReadDetails(fields, 6) with { CatalogSource = source }
            };
            catalog.Add(id, new CatalogFood(id, fields[1], nutrition)
            {
                Portions = portions.TryGetValue(sourceId, out var reported) ? reported : []
            });
        }
    }

    private static async Task<Dictionary<int, (string? Category, string? Drink)>> LoadEvidenceAsync(Func<string, Task<Stream>> open)
    {
        await using var stream = await open("usda-sr-legacy-evidence.tsv").ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        await reader.ReadLineAsync().ConfigureAwait(false);
        var evidence = new Dictionary<int, (string?, string?)>();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } row)
        {
            var fields = row.Split('\t');
            int id = int.Parse(fields[0], CultureInfo.InvariantCulture);
            evidence.Add(id, (fields[1] == "-" ? null : fields[1], fields[2] == "-" ? null : fields[2]));
        }
        return evidence;
    }

    private static async Task<Dictionary<int, NutritionDetails>> LoadNutritionDetailsAsync(Func<string, Task<Stream>> open)
    {
        await using var stream = await open("usda-sr-legacy-facts.tsv").ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        await reader.ReadLineAsync().ConfigureAwait(false);
        var facts = new Dictionary<int, NutritionDetails>();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } row)
        {
            var fields = row.Split('\t');
            int id = int.Parse(fields[0], CultureInfo.InvariantCulture);
            facts.Add(id, ReadDetails(fields, 1));
        }
        return facts;
    }

    private static NutritionDetails ReadDetails(string[] fields, int start) => new(
        ParseAmount(fields[start]), ParseAmount(fields[start + 1]), ParseAmount(fields[start + 2]), ParseAmount(fields[start + 3]),
        ParseAmount(fields[start + 4]), ParseAmount(fields[start + 5]), ParseAmount(fields[start + 6]), ParseAmount(fields[start + 7]),
        ParseAmount(fields[start + 8]), ParseAmount(fields[start + 9]), ParseAmount(fields[start + 10]), ParseAmount(fields[start + 11]),
        ParseAmount(fields[start + 12]), ParseAmount(fields[start + 13]), ParseAmount(fields[start + 14]))
    {
        VitaminC = ParseAmount(fields[start + 15]),
        VitaminB12 = ParseAmount(fields[start + 16]),
        TotalFolate = ParseAmount(fields[start + 17]),
        Copper = ParseAmount(fields[start + 18]),
        Manganese = ParseAmount(fields[start + 19])
    };

    private static double? ParseAmount(string text) =>
        text is "" or "-" ? null : double.Parse(text, CultureInfo.InvariantCulture);
}
