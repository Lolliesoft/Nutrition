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
    // A suggestion, saved food or filtered search needn't parse every packaged file.
    // Cancel only the caller's wait. Other screens share the same immutable data.
    private readonly Dictionary<CatalogSource, Lazy<Task<CatalogData>>> sources =
        Enum.GetValues<CatalogSource>().ToDictionary(source => source,
            source => new Lazy<Task<CatalogData>>(() => Task.Run(() => LoadAsync(openAsset, source))));

    private sealed class CatalogData(Dictionary<int, CatalogFood> foods)
    {
        internal Dictionary<int, CatalogFood> Foods { get; } = foods;
        internal Lazy<Task<SearchIndex>> Index { get; } = new(() => Task.Run(() => new SearchIndex(foods.Values)));
    }

    private sealed record Entry(CatalogFood Food, string[] Words);

    private sealed class SearchIndex
    {
        private readonly List<Entry> all;
        private readonly Dictionary<string, List<Entry>> prefixes = new(StringComparer.Ordinal);

        internal SearchIndex(ICollection<CatalogFood> foods)
        {
            all = new(foods.Count);
            // Reuse common words within this catalog without interning strings for the process lifetime.
            var vocabulary = new HashSet<string>(StringComparer.Ordinal);
            foreach (var food in foods)
            {
                var entry = new Entry(food, CatalogWords(food.Name));
                all.Add(entry);
                for (int i = 0; i < entry.Words.Length; i++)
                {
                    string word = entry.Words[i];
                    if (vocabulary.TryGetValue(word, out var shared)) entry.Words[i] = shared;
                    else vocabulary.Add(word);
                    if (word.Length < 3) continue;
                    string prefix = word[..3];
                    if (!prefixes.TryGetValue(prefix, out var bucket)) prefixes.Add(prefix, bucket = []);
                    if (bucket.Count == 0 || !ReferenceEquals(bucket[^1], entry)) bucket.Add(entry);
                }
            }
        }

        internal IReadOnlyList<Entry> Candidates(string[] words)
        {
            // AlternateFoodWord preserves the first three letters. Use the rarest
            // required prefix, then let RankMatch apply the full matching rules.
            var candidates = all;
            foreach (string word in words)
            {
                if (word.Length < 3) continue;
                if (!prefixes.TryGetValue(word[..3], out var bucket)) return [];
                if (bucket.Count < candidates.Count) candidates = bucket;
            }
            return candidates;
        }
    }

    internal async Task<CatalogFood?> GetAsync(int id)
    {
        foreach (var data in sources.Values)
            if ((await data.Value.ConfigureAwait(false)).Foods.TryGetValue(id, out var food)) return food;
        return null;
    }

    internal async Task<IReadOnlyList<CatalogFood>> GetByIdsAsync(IReadOnlySet<int> ids, CancellationToken token = default)
    {
        var matches = new List<CatalogFood>();
        foreach (var data in sources.Values)
        {
            if (matches.Count == ids.Count) break;
            token.ThrowIfCancellationRequested();
            var catalog = await data.Value.WaitAsync(token).ConfigureAwait(false);
            foreach (int id in ids)
                if (catalog.Foods.TryGetValue(id, out var food)) matches.Add(food);
        }
        return matches;
    }

    internal async Task<IReadOnlyList<CatalogFood>> SearchAsync(string query, CatalogSource? source = null,
        CancellationToken token = default, FoodDiscovery? discovery = null)
    {
        token.ThrowIfCancellationRequested();
        var words = CatalogWords(query);
        if (words.Length == 0)
        {
            var catalog = await sources[source ?? CatalogSource.UsdaSrLegacy].Value.WaitAsync(token).ConfigureAwait(false);
            return source is null or CatalogSource.UsdaSrLegacy
                ? catalog.Foods.Values.Where(food => SuggestedFoodIds.Contains(food.Id)).ToArray()
                : catalog.Foods.Values.OrderBy(food => food.Name, StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
        }

        // Each source owns a separate stream and index. Overlap their first reads
        // for All while keeping filtered searches and suggestions lazy.
        async Task<SearchIndex> ReadIndex(Lazy<Task<CatalogData>> data)
        {
            token.ThrowIfCancellationRequested();
            var catalog = await data.Value.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return await catalog.Index.Value.WaitAsync(token).ConfigureAwait(false);
        }
        SearchIndex[] indexes = source.HasValue
            ? [await ReadIndex(sources[source.Value]).ConfigureAwait(false)]
            : await Task.WhenAll(sources.Values.Select(ReadIndex)).ConfigureAwait(false);
        var alternateWords = words.Select(AlternateFoodWord).ToArray();
        return await Task.Run(() => indexes.SelectMany(index => index.Candidates(words))
            .Select(entry =>
            {
                token.ThrowIfCancellationRequested();
                return (entry.Food, Rank: RankMatch(words, alternateWords, entry.Words));
            })
            .Where(entry => entry.Rank.HasValue)
            // Rank before the cutoff, so a favorite outside the ordinary top 60
            // can surface without displacing an exact food with a partial match.
            .OrderByDescending(entry => (entry.Rank!.Value.Strength,
                discovery?.Interest(FoodFavorite.ForCatalog(entry.Food.Id)), entry.Rank))
            .ThenBy(entry => entry.Food.Name.Length)
            .ThenBy(entry => entry.Food.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Food.Id)
            .Take(ResultLimit)
            .Select(entry => entry.Food)
            .ToArray(), token).ConfigureAwait(false);
    }

    private static (int Strength, bool LeadingPhrase, int FirstPosition, int Span, int Brevity)?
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
                for (int j = 0; j < name.Length; j++)
                    if (name[j].StartsWith(term, StringComparison.Ordinal)) { index = j; break; }
                wholeWords = false;
            }
            if (index < 0)
                return null;
            first = Math.Min(first, index);
            last = Math.Max(last, index);
        }

        bool wholeName = wholeWords && name.Length == query.Length && name.All(word => query.Contains(word) || alternatives.Contains(word));
        bool leading = name.AsSpan().StartsWith(query);
        int strength = wholeName ? (leading ? 3 : 2) : wholeWords ? 1 : 0;
        return (strength, leading, -first, first - last, -name.Length);
    }

    internal static string[] CatalogWords(string text)
    {
        if (Ascii.IsValid(text))
        {
            string ascii = string.Create(text.Length, text, static (span, input) =>
            {
                for (int i = 0; i < input.Length; i++)
                {
                    char c = input[i];
                    span[i] = char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ';
                }
            });
            return SplitWords(ascii);
        }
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

        return SplitWords(normalized.ToString());
    }

    private static string[] SplitWords(string normalized)
    {
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++) words[i] = FoodWord(words[i]);
        return words;
    }

    internal static Func<string, int> MatchStrength(string query)
    {
        var terms = CatalogWords(query);
        var alternatives = terms.Select(AlternateFoodWord).ToArray();
        return name => terms.Length == 0 ? 0 : RankMatch(terms, alternatives, CatalogWords(name))?.Strength ?? 0;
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

    private static async Task<CatalogData> LoadAsync(Func<string, Task<Stream>> open, CatalogSource source)
    {
        if (source == CatalogSource.UsdaSrLegacy)
            return new(await ReadLegacyAsync(open).ConfigureAwait(false));
        string asset = source switch
        {
            CatalogSource.UsdaFndds => "usda-fndds",
            CatalogSource.CanadianNutrientFile => "health-canada-cnf",
            CatalogSource.UsdaFoundation => "usda-foundation",
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
        var catalog = new Dictionary<int, CatalogFood>();
        await AddSourceAsync(catalog, open, asset, source).ConfigureAwait(false);
        return new(catalog);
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
