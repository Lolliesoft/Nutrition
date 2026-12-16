namespace CalorieContext.Mobile;

internal sealed record RecipeInfo(bool Favorite = false, string Category = "", string Notes = "", string? Directions = null)
{
    internal static readonly RecipeInfo Empty = new();
    internal static readonly string[] Categories = ["Breakfast", "Lunch", "Dinner", "Snacks", "Desserts"];
    internal bool IsValid => Category is { Length: <= 40 } && !Category.Any(char.IsControl)
        && Notes is { Length: <= 4000 } && Directions is null or { Length: <= 24000 };

    internal static string[] Choices(IEnumerable<Recipe> recipes) => Categories.Concat(
        recipes.Select(r => r.Info.Category).Where(c => c.Length > 0).Order(StringComparer.CurrentCultureIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static bool Matches(Recipe recipe, string? query, string? category, bool favorites, bool imported)
    {
        if (favorites && !recipe.Info.Favorite || imported && recipe.Reference is null ||
            category is not null && !category.Equals(recipe.Info.Category, StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrWhiteSpace(query)) return true;
        return query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word =>
            recipe.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            recipe.Ingredients.Any(item => item.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase)));
    }
}

// Both JPEGs are re-encoded locally. Bound the encoded and decoded dimensions on restore too.
internal sealed record RecipePhoto(byte[] Jpeg, byte[] Thumbnail)
{
    internal const int LargestSide = 1080, PreviewSide = 180;
    internal const int MaxBytes = 600 * 1024, MaxPreviewBytes = 32 * 1024;
    internal bool IsValid => ValidImage(Jpeg, MaxBytes, LargestSide) && ValidImage(Thumbnail, MaxPreviewBytes, PreviewSide);

    internal static bool ValidImage(byte[]? data, int limit, int side)
    {
        if (data is not { Length: >= 14 } || data.Length > limit || data[0] != 0xff || data[1] != 0xd8 ||
            data[^2] != 0xff || data[^1] != 0xd9) return false;
        for (int i = 2; i + 9 < data.Length && data[i] == 0xff;)
        {
            int marker = data[i + 1], size = data[i + 2] * 256 + data[i + 3];
            if (size < 2 || i + size + 2 > data.Length || marker == 0xda) return false;
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                int height = data[i + 5] * 256 + data[i + 6], width = data[i + 7] * 256 + data[i + 8];
                return size >= 8 && width > 0 && height > 0 && width <= side && height <= side;
            }
            i += 2 + size;
        }
        return false;
    }
}

internal sealed class CookingSession(Recipe recipe)
{
    internal string[] Steps { get; } = recipe.Directions.Split(['\n', '\r'],
        StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    internal int Index { get; private set; }
    internal bool[] Checked { get; } = new bool[recipe.Ingredients.Count];
    internal bool HasNext => Index + 1 < Steps.Length;
    internal void Move(int delta) => Index = Math.Clamp(Index + delta, 0, Math.Max(Steps.Length - 1, 0));
}
