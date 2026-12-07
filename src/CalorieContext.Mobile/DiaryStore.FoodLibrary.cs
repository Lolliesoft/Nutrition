using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record CustomFood(string Id, string Name, string Serving, Nutrition PerServing)
{
    internal DiaryEntry ForDiary(DateOnly day, string meal, double servings)
    {
        var portion = PerServing.Scale(servings);
        return new DiaryEntry(0, day, meal, Name, null, null, portion with
        {
            Details = portion.Details with { CustomFoodId = Id }
        })
        {
            Serving = Serving,
            Quantity = servings
        };
    }
}

internal enum FavoriteSource { Usda, Custom, MyLabels, OpenFoodFacts }

internal readonly record struct FoodFavorite(FavoriteSource Source, string Key)
{
    internal static FoodFavorite ForCatalog(int id) => new(FavoriteSource.Usda, id.ToString(CultureInfo.InvariantCulture));
    internal static FoodFavorite ForCustom(string id) => new(FavoriteSource.Custom, id);
    internal static FoodFavorite ForProduct(ProductSource source, string barcode) =>
        new(source == ProductSource.OpenFoodFacts ? FavoriteSource.OpenFoodFacts : FavoriteSource.MyLabels, barcode);

    internal static FoodFavorite? ForEntry(DiaryEntry? entry)
    {
        if (entry?.FoodId is int id)
            return ForCatalog(id);
        if (entry?.Nutrition.Details.CustomFoodId is string customId)
            return ForCustom(customId);
        if (entry?.Nutrition.Details.ProductSource is { } product &&
            GlobalTradeItemNumber.Normalize(product.Barcode) is string barcode)
            return ForProduct(product.Source, barcode);
        return null;
    }
}

internal sealed partial class DiaryStore
{
    private const string CustomFoodTable = "custom_foods";
    private const string CustomFoodColumns = "id, name, serving, calories, protein, carbs, fat, nutrition_details";
    private const string FavoriteFoodTable = "favorite_foods";
    private const string FavoriteFoodColumns = "source, food_key";

    private static void CreateFoodLibrary(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {CustomFoodTable} (
                id TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 32),
                name TEXT NOT NULL CHECK (length(trim(name)) > 0),
                serving TEXT NOT NULL CHECK (length(trim(serving)) > 0),
                calories REAL NOT NULL CHECK (calories >= 0),
                protein REAL,
                carbs REAL,
                fat REAL,
                nutrition_details TEXT
            );
            CREATE TABLE {FavoriteFoodTable} (
                source INTEGER NOT NULL CHECK (source BETWEEN 0 AND 3),
                food_key TEXT NOT NULL CHECK (length(food_key) > 0),
                PRIMARY KEY (source, food_key)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<CustomFood> ReadCustomFoods()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT {CustomFoodColumns} FROM {CustomFoodTable} ORDER BY name COLLATE NOCASE, id;";
        using var rows = command.ExecuteReader();
        var items = new List<CustomFood>();
        while (rows.Read())
            items.Add(new(rows.GetString(0), rows.GetString(1), rows.GetString(2), ReadNutrition(rows, 3, 7)));
        return items;
    }

    internal void SaveCustomFood(CustomFood food, bool editing, DiaryEntry? entry = null,
        EntryDestination destination = EntryDestination.Diary)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = editing ? $"""
            UPDATE {CustomFoodTable} SET name = $name, serving = $serving, calories = $calories,
                protein = $protein, carbs = $carbs, fat = $fat, nutrition_details = $details WHERE id = $id;
            """ : $"""
            INSERT INTO {CustomFoodTable} ({CustomFoodColumns})
            VALUES ($id, $name, $serving, $calories, $protein, $carbs, $fat, $details);
            """;
        command.Parameters.AddWithValue("$id", food.Id);
        command.Parameters.AddWithValue("$name", food.Name.Trim());
        command.Parameters.AddWithValue("$serving", food.Serving.Trim());
        BindNutrition(command, food.PerServing);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("This custom food no longer exists.");
        if (entry is not null)
            Save(db, transaction, entry, destination);
        transaction.Commit();
    }

    internal void DeleteCustomFood(CustomFood food)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {CustomFoodTable} WHERE id = $key;";
        command.Parameters.AddWithValue("$key", food.Id);
        command.ExecuteNonQuery();
        WriteFavorite(db, transaction, FoodFavorite.ForCustom(food.Id), enabled: false);
        transaction.Commit();
    }

    internal IReadOnlySet<FoodFavorite> ReadFoodFavorites()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT {FavoriteFoodColumns} FROM {FavoriteFoodTable};";
        using var rows = command.ExecuteReader();
        var favorites = new HashSet<FoodFavorite>();
        while (rows.Read())
            favorites.Add(new((FavoriteSource)rows.GetInt32(0), rows.GetString(1)));
        return favorites;
    }

    internal void SetFoodFavorite(FoodFavorite favorite, bool enabled)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        if (enabled && !FavoriteFoodExists(db, transaction, favorite))
            throw new InvalidDataException("This food is no longer in your library.");
        WriteFavorite(db, transaction, favorite, enabled);
        transaction.Commit();
    }

    internal bool? ReadFavoriteState(FoodFavorite favorite)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        if (!FavoriteFoodExists(db, transaction, favorite))
            return null;
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT 1 FROM {FavoriteFoodTable} WHERE source = $source AND food_key = $key;";
        command.Parameters.AddWithValue("$source", (int)favorite.Source);
        command.Parameters.AddWithValue("$key", favorite.Key);
        return command.ExecuteScalar() is not null;
    }

    private static bool FavoriteFoodExists(SqliteConnection db, SqliteTransaction transaction, FoodFavorite favorite)
    {
        if (favorite.Source == FavoriteSource.Usda)
            return true;
        var (table, column) = favorite.Source switch
        {
            FavoriteSource.Custom => (CustomFoodTable, "id"),
            FavoriteSource.MyLabels => (MyProductTable, "barcode"),
            FavoriteSource.OpenFoodFacts => (OffProductTable, "barcode"),
            _ => throw new InvalidDataException("This food source is unavailable.")
        };
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT 1 FROM {table} WHERE {column} = $key;";
        command.Parameters.AddWithValue("$key", favorite.Key);
        return command.ExecuteScalar() is not null;
    }

    private static void WriteFavorite(SqliteConnection db, SqliteTransaction transaction, FoodFavorite favorite, bool enabled)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = enabled
            ? $"INSERT INTO {FavoriteFoodTable} ({FavoriteFoodColumns}) VALUES ($source, $key) ON CONFLICT DO NOTHING;"
            : $"DELETE FROM {FavoriteFoodTable} WHERE source = $source AND food_key = $key;";
        command.Parameters.AddWithValue("$source", (int)favorite.Source);
        command.Parameters.AddWithValue("$key", favorite.Key);
        command.ExecuteNonQuery();
    }
}
