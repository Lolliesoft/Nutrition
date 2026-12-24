using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record ProblemFood(string Key, string Name)
{
    internal const int MaxNameLength = 300;

    internal static string KeyFor(FoodFavorite food) => $"{food.Source}:{food.Key}";
    internal static string RecipeKey(string id) => $"Recipe:{id}";

    internal static string? KeyFor(DiaryEntry? entry)
    {
        if (entry is null)
            return null;
        if (FoodFavorite.ForEntry(entry) is FoodFavorite identified)
            return KeyFor(identified);
        if (entry.Nutrition.Details.RecipeId is string recipe)
            return RecipeKey(recipe);
        string name = entry.Name.Trim();
        return name.Length is > 0 and <= MaxNameLength ? $"Manual:{name.ToUpperInvariant()}" : null;
    }

    internal static bool ValidKey(string key)
    {
        int separator = key.IndexOf(':');
        if (separator < 1)
            return false;
        string value = key[(separator + 1)..];
        return key[..separator] switch
        {
            "Usda" or "UsdaBranded" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0,
            "Custom" or "Recipe" => Guid.TryParseExact(value, "N", out _),
            "MyLabels" or "OpenFoodFacts" => GlobalTradeItemNumber.Normalize(value) == value,
            "Manual" => value.Length is > 0 and <= MaxNameLength && !string.IsNullOrWhiteSpace(value),
            _ => false
        };
    }
}

internal sealed partial class DiaryStore
{
    private const string ProblemFoodsTable = "problem_foods";
    private const string ProblemFoodColumns = "food_key, name";

    private static void CreateProblemFoods(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {ProblemFoodsTable} (
                food_key TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND {ProblemFood.MaxNameLength})
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<ProblemFood> ReadProblemFoods()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadProblemFoods(command);
    }

    private static List<ProblemFood> ReadProblemFoods(SqliteCommand command)
    {
        command.CommandText = $"SELECT {ProblemFoodColumns} FROM main.{ProblemFoodsTable} ORDER BY name COLLATE NOCASE, food_key;";
        var items = new List<ProblemFood>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not string key || !ProblemFood.ValidKey(key) ||
                rows.GetValue(1) is not string { Length: <= ProblemFood.MaxNameLength } name || string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("The problem foods list contains an unreadable entry.");
            items.Add(new(key, name));
        }
        return items;
    }

    internal bool IsProblemFood(string key)
    {
        using var db = Open();
        return IsProblemFood(db, null, key);
    }

    private static bool IsProblemFood(SqliteConnection db, SqliteTransaction? transaction, string key)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT EXISTS(SELECT 1 FROM {ProblemFoodsTable} WHERE food_key = $key);";
        command.Parameters.AddWithValue("$key", key);
        return Equals(command.ExecuteScalar(), 1L);
    }

    internal void SetProblemFood(ProblemFood item, bool marked)
    {
        if (!ProblemFood.ValidKey(item.Key))
            throw new ArgumentException("This food has no supported identifier.");
        using var db = Open();
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$key", item.Key);
        if (marked)
        {
            string name = item.Name.Trim();
            if (name.Length is 0 or > ProblemFood.MaxNameLength)
                throw new ArgumentException("Enter a shorter food name to mark it.");
            command.CommandText = $"""
                INSERT INTO {ProblemFoodsTable} ({ProblemFoodColumns}) VALUES ($key, $name)
                ON CONFLICT(food_key) DO UPDATE SET name = excluded.name;
                """;
            command.Parameters.AddWithValue("$name", name);
        }
        else
        {
            command.CommandText = $"DELETE FROM {ProblemFoodsTable} WHERE food_key = $key;";
        }
        command.ExecuteNonQuery();
    }
}
