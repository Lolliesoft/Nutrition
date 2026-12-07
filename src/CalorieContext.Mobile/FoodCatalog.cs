using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record CatalogFood(int Id, string Name, Nutrition Per100Grams);

internal sealed class FoodCatalog
{
    private const int ResultLimit = 60;

    private static readonly int[] SuggestedFoodIds = [171688, 173944, 173424, 168878];
    private readonly Lazy<Task<List<CatalogFood>>> foods = new(LoadAsync);

    internal async Task<CatalogFood?> GetAsync(int id) => (await foods.Value).Find(food => food.Id == id);

    internal async Task<IReadOnlyList<CatalogFood>> GetByIdsAsync(IReadOnlySet<int> ids) =>
        ids.Count == 0 ? [] : (await foods.Value).Where(food => ids.Contains(food.Id)).ToArray();

    internal async Task<IReadOnlyList<CatalogFood>> SearchAsync(string query)
    {
        var catalog = await foods.Value;
        var words = SearchWords(query);
        if (words.Length == 0)
            return catalog.Where(food => SuggestedFoodIds.Contains(food.Id)).ToArray();

        return catalog
            .Where(food => MatchesWords(food.Name, words))
            .OrderByDescending(food => food.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Take(ResultLimit)
            .ToArray();
    }

    internal static string[] SearchWords(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    internal static bool MatchesWords(string name, IEnumerable<string> words) =>
        words.All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static async Task<List<CatalogFood>> LoadAsync()
    {
        await using var stream = await FileSystem.OpenAppPackageFileAsync("usda-sr-legacy.tsv");
        using var reader = new StreamReader(stream);
        var facts = await LoadNutritionDetailsAsync().ConfigureAwait(false);
        var evidence = await LoadEvidenceAsync().ConfigureAwait(false);
        await reader.ReadLineAsync().ConfigureAwait(false);
        var catalog = new List<CatalogFood>();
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
            catalog.Add(new CatalogFood(id, fields[1], nutrition));
        }
        return catalog;
    }

    private static async Task<Dictionary<int, (string? Category, string? Drink)>> LoadEvidenceAsync()
    {
        await using var stream = await FileSystem.OpenAppPackageFileAsync("usda-sr-legacy-evidence.tsv");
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

    private static async Task<Dictionary<int, NutritionDetails>> LoadNutritionDetailsAsync()
    {
        await using var stream = await FileSystem.OpenAppPackageFileAsync("usda-sr-legacy-facts.tsv");
        using var reader = new StreamReader(stream);
        await reader.ReadLineAsync().ConfigureAwait(false);
        var facts = new Dictionary<int, NutritionDetails>();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } row)
        {
            var fields = row.Split('\t');
            int id = int.Parse(fields[0], CultureInfo.InvariantCulture);
            facts.Add(id, new NutritionDetails(
                ParseAmount(fields[1]), ParseAmount(fields[2]), ParseAmount(fields[3]), ParseAmount(fields[4]),
                ParseAmount(fields[5]), ParseAmount(fields[6]), ParseAmount(fields[7]), ParseAmount(fields[8]),
                ParseAmount(fields[9]), ParseAmount(fields[10]), ParseAmount(fields[11]), ParseAmount(fields[12]),
                ParseAmount(fields[13]), ParseAmount(fields[14]), ParseAmount(fields[15])));
        }
        return facts;
    }

    private static double? ParseAmount(string text) =>
        text is "" or "-" ? null : double.Parse(text, CultureInfo.InvariantCulture);
}
