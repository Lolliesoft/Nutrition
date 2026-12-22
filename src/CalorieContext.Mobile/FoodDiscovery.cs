namespace CalorieContext.Mobile;

// A snapshot for a single visit to Foods. No diary data is added to the shared catalogs.
internal sealed class FoodDiscovery
{
    private readonly IReadOnlySet<FoodFavorite> favorites;
    private readonly IReadOnlySet<string> marked;
    private readonly Dictionary<FoodFavorite, FoodSuggestion> usage = [];
    internal FoodSuggestion[] Suggestions { get; }

    internal FoodDiscovery(FoodSuggestion[] suggestions, IReadOnlySet<FoodFavorite> favorites, IReadOnlySet<string> marked)
    {
        Suggestions = suggestions;
        this.favorites = favorites;
        this.marked = marked;
        foreach (var item in suggestions)
            if (FoodFavorite.ForEntry(item.Food) is { } key) usage.TryAdd(key, item);
    }

    internal bool IsMarked(FoodFavorite? key) =>
        key is { } food && marked.Count > 0 && marked.Contains(ProblemFood.KeyFor(food));

    internal (bool Favorite, int MealDays, int Days) Interest(FoodFavorite? key)
    {
        if (key is not { } food || IsMarked(food)) return default;
        usage.TryGetValue(food, out var item);
        return (favorites.Contains(food), item?.MealDays ?? 0, item?.Days ?? 0);
    }
}

internal static class FoodSearchHistory
{
    // Preserve the user's selected order for equally relevant results (Latest or For you).
    internal static IEnumerable<T> Matches<T>(IEnumerable<T> foods, string query, Func<T, DiaryEntry> entry)
    {
        var words = FoodCatalog.SearchWords(query);
        if (words.Length == 0) return foods;
        var strength = FoodCatalog.MatchStrength(query);
        return foods.Where(item =>
        {
            var food = entry(item);
            return FoodCatalog.MatchesWords($"{food.Name} {food.Nutrition.Details.ProductSource?.Brand}", words);
        }).OrderByDescending(item => strength(entry(item).Name));
    }

    private const int Limit = 5;

    // Save intentional name searches only. Numbers, product codes, unfinished
    // keystrokes and imported recipe text do not belong in recent searches.
    private static string? Term(string text)
    {
        string term = string.Join(" ", FoodCatalog.SearchWords(text));
        return term.Length is >= 2 and <= 64 && term.Any(char.IsLetter)
            && !term.Contains("://", StringComparison.Ordinal) && !new LabelSearch(term).IsCode ? term : null;
    }

    internal static string[] Read(string stored) => stored.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(Term).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(Limit).ToArray();

    internal static string Remember(string stored, string query) =>
        Term(query) is { } term ? string.Join("\n", Read(term + "\n" + stored)) : stored;

    internal static string[] Completions(string query, string[] recent, IEnumerable<string> names)
    {
        if (query.Length == 0) return recent;
        if (new LabelSearch(query).IsCode) return [];
        return recent.Where(term => term.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Concat(names.Select(name => name.Trim()).Where(name => name.Length is > 0 and <= 64))
            .Where(name => !string.Equals(name, query, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToArray();
    }
}
