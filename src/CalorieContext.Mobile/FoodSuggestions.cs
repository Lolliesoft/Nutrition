using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record FoodSuggestion(DiaryEntry Food, int Days, int MealDays, bool Favorite)
{
    internal string Reason => (MealDays > 0 ? $"{Food.Meal} · {MealDays}" : $"{Days}")
        + ((MealDays > 0 ? MealDays : Days) == 1 ? " day" : " days") + (Favorite ? " · Favorite" : "");

    // One vote per date. Splitting a portion or copying within a day should not boost its rank.
    internal static FoodSuggestion[] Rank(IReadOnlyList<DiaryEntry> history, string? meal,
        IReadOnlySet<FoodFavorite> favorites, IReadOnlySet<string> marked) =>
        history.GroupBy(ProblemFood.KeyFor)
            .Where(group => group.Key != null && !marked.Contains(group.Key))
            .Select(group =>
            {
                var usual = group.Where(e => e.Meal == meal).ToArray();
                var last = (usual.Length == 0 ? (IEnumerable<DiaryEntry>)group : usual)
                    .OrderByDescending(e => e.Day).ThenByDescending(e => e.Id).First();
                return new FoodSuggestion(last, group.Select(e => e.Day).Distinct().Count(),
                    usual.Select(e => e.Day).Distinct().Count(), FoodFavorite.ForEntry(last) is { } key && favorites.Contains(key));
            })
            .OrderByDescending(item => item.MealDays > 0)
            .ThenByDescending(item => item.Favorite)
            .ThenByDescending(item => item.MealDays)
            .ThenByDescending(item => item.Days)
            .ThenByDescending(item => item.Food.Day)
            .ThenBy(item => item.Food.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
}

internal sealed partial class DiaryStore
{
    internal FoodSuggestion[] ReadSuggestions(DateOnly through, string? meal, IReadOnlySet<FoodFavorite> favorites) =>
        ReadFoodDiscovery(through, meal, favorites).Suggestions;

    internal FoodDiscovery ReadFoodDiscovery(DateOnly through, string? meal, IReadOnlySet<FoodFavorite> favorites)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var marked = ReadProblemFoods(command).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        command.CommandText = $"SELECT {EntryColumns} FROM entries WHERE day BETWEEN $start AND $end ORDER BY day DESC, id DESC LIMIT 2000;";
        command.Parameters.AddWithValue("$start", DayKey(DateOnly.FromDayNumber(Math.Max(0, through.DayNumber - 29))));
        command.Parameters.AddWithValue("$end", DayKey(through));
        return new(FoodSuggestion.Rank(ReadEntries(command), meal, favorites, marked), favorites, marked);
    }
}
