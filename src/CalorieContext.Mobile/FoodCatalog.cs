using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record CatalogFood(int Id, string Name, Nutrition Per100Grams)
{
    public string Energy => $"{Per100Grams.Calories:0.#} kcal / 100 g";
}

internal sealed class FoodCatalog
{
    private const int ResultLimit = 60;

    private static readonly int[] SuggestedFoodIds = [171688, 173944, 173424, 168878];
    private readonly Lazy<Task<List<CatalogFood>>> foods = new(LoadAsync);

    internal async Task<CatalogFood?> GetAsync(int id) => (await foods.Value).Find(food => food.Id == id);

    internal async Task<IReadOnlyList<CatalogFood>> SearchAsync(string query)
    {
        var catalog = await foods.Value;
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return catalog.Where(food => SuggestedFoodIds.Contains(food.Id)).ToArray();

        return catalog
            .Where(food => words.All(word => food.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(food => food.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Take(ResultLimit)
            .ToArray();
    }

    private static async Task<List<CatalogFood>> LoadAsync()
    {
        await using var stream = await FileSystem.OpenAppPackageFileAsync("usda-sr-legacy.tsv");
        using var reader = new StreamReader(stream);
        await reader.ReadLineAsync().ConfigureAwait(false);
        var catalog = new List<CatalogFood>();
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } row)
        {
            var fields = row.Split('\t');
            var nutrition = new Nutrition(double.Parse(fields[2], CultureInfo.InvariantCulture),
                ParseAmount(fields[3]), ParseAmount(fields[4]), ParseAmount(fields[5]));
            catalog.Add(new CatalogFood(int.Parse(fields[0], CultureInfo.InvariantCulture), fields[1], nutrition));
        }
        return catalog;
    }

    private static double? ParseAmount(string text) => text.Length == 0 ? null : double.Parse(text, CultureInfo.InvariantCulture);
}
