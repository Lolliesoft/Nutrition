using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record CustomFood(string Id, string Name, string Serving, Nutrition PerServing)
{
    private Nutrition IdentifiedServing => PerServing with { Details = PerServing.Details with { CustomFoodId = Id } };

    internal RecipeIngredient ForRecipe() => new(Name, 1, Serving, null, IdentifiedServing);

    internal DiaryEntry ForDiary(DateOnly day, string meal, double amount, PortionUnit unit = PortionUnit.Servings) =>
        DiaryEntry.FromLibraryServing(day, meal, Name, Serving, IdentifiedServing, amount, unit);
}

internal enum FavoriteSource { Usda, Custom, MyLabels, OpenFoodFacts, UsdaBranded }

internal readonly record struct FoodFavorite(FavoriteSource Source, string Key)
{
    internal static FoodFavorite ForCatalog(int id) => new(FavoriteSource.Usda, id.ToString(CultureInfo.InvariantCulture));
    internal static FoodFavorite ForCustom(string id) => new(FavoriteSource.Custom, id);
    internal static FoodFavorite ForProduct(ProductSource source, string key) => new(source switch
    {
        ProductSource.OpenFoodFacts => FavoriteSource.OpenFoodFacts,
        ProductSource.UsdaBranded => FavoriteSource.UsdaBranded,
        _ => FavoriteSource.MyLabels
    }, key);

    internal static FoodFavorite? ForEntry(DiaryEntry? entry) =>
        entry is null ? null : ForFood(entry.FoodId, entry.Nutrition.Details);

    internal static FoodFavorite? ForFood(int? foodId, NutritionDetails details)
    {
        if (foodId is int id)
            return ForCatalog(id);
        if (details.CustomFoodId is string customId)
            return ForCustom(customId);
        if (details.ProductSource is { Source: ProductSource.UsdaBranded, FdcId: int fdcId and > 0 })
            return ForProduct(ProductSource.UsdaBranded, fdcId.ToString(CultureInfo.InvariantCulture));
        if (details.ProductSource is { Source: not ProductSource.UsdaBranded } product &&
            GlobalTradeItemNumber.Normalize(product.Barcode) is string barcode)
            return ForProduct(product.Source, barcode);
        return null;
    }
}

internal sealed partial class DiaryStore
{
    private const string CustomFoodTable = "custom_foods";
    private const string CustomFoodValueColumns = "id, name, serving, calories, protein, carbs, fat, nutrition_details";
    private const string CustomFoodColumns = CustomFoodValueColumns + ", " + CustomFoodSyncStorage.MetadataColumns;
    private const string FavoriteFoodTable = "favorite_foods";
    private const string FavoriteFoodColumns = "source, food_key";

    private static void CreateFoodLibrary(SqliteCommand command)
    {
        CreateCustomFoodTable(command);
        CreateFavoriteFoodTable(command);
    }

    private static void CreateFavoriteFoodTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {FavoriteFoodTable} (
                source INTEGER NOT NULL CHECK (source BETWEEN 0 AND {(int)FavoriteSource.UsdaBranded}),
                food_key TEXT NOT NULL CHECK (length(food_key) > 0),
                PRIMARY KEY (source, food_key)
            );
            """;
        command.ExecuteNonQuery();
    }

    private static void UpgradeFavoriteFoodSources(SqliteCommand command)
    {
        const string oldTable = FavoriteFoodTable + "_v26";
        command.CommandText = $"ALTER TABLE {FavoriteFoodTable} RENAME TO {oldTable};";
        command.ExecuteNonQuery();
        CreateFavoriteFoodTable(command);
        command.CommandText = $"""
            INSERT INTO {FavoriteFoodTable} ({FavoriteFoodColumns}) SELECT {FavoriteFoodColumns} FROM {oldTable};
            DROP TABLE {oldTable};
            """;
        command.ExecuteNonQuery();
    }

    private static void CreateCustomFoodTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {CustomFoodTable} (
                id TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 32),
                name TEXT NOT NULL CHECK (length(trim(name)) > 0),
                serving TEXT NOT NULL CHECK (length(trim(serving)) > 0),
                calories REAL CHECK (calories >= 0),
                protein REAL,
                carbs REAL,
                fat REAL,
                nutrition_details TEXT,
                transfer_id TEXT,
                transfer_revision TEXT,
                transfer_snapshot TEXT
            );
            """;
        command.ExecuteNonQuery();
    }

    private static void UpgradeCustomFoodTable(SqliteCommand command)
    {
        command.CommandText = $"ALTER TABLE {CustomFoodTable} RENAME TO prior_custom_foods;";
        command.ExecuteNonQuery();
        CreateCustomFoodTable(command);
        command.CommandText = $"""
            INSERT INTO {CustomFoodTable} ({CustomFoodValueColumns}) SELECT {CustomFoodValueColumns} FROM prior_custom_foods;
            DROP TABLE prior_custom_foods;
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<CustomFood> ReadCustomFoods()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadCustomFoods(command);
    }

    private static IReadOnlyList<CustomFood> ReadCustomFoods(SqliteCommand command)
    {
        command.CommandText = $"SELECT {CustomFoodValueColumns} FROM {CustomFoodTable} ORDER BY name COLLATE NOCASE, id;";
        using var rows = command.ExecuteReader();
        var items = new List<CustomFood>();
        while (rows.Read())
            items.Add(new(rows.GetString(0), rows.GetString(1), rows.GetString(2), ReadNutrition(rows, 3, 7)));
        return items;
    }

    // Recent rows already contain their nutrition. Only check whether their original
    // library keys still exist before enabling the favorite buttons.
    internal IReadOnlySet<FoodFavorite> ReadLibraryKeys()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"""
            SELECT {(int)FavoriteSource.Custom}, id FROM {CustomFoodTable}
            UNION ALL SELECT {(int)FavoriteSource.MyLabels}, barcode FROM {MyProductTable}
            UNION ALL SELECT {(int)FavoriteSource.OpenFoodFacts}, barcode FROM {OffProductTable}
            UNION ALL SELECT {(int)FavoriteSource.UsdaBranded}, CAST(fdc_id AS TEXT) FROM {BrandedProductTable};
            """;
        using var rows = command.ExecuteReader();
        var keys = new HashSet<FoodFavorite>();
        while (rows.Read()) keys.Add(new((FavoriteSource)rows.GetInt32(0), rows.GetString(1)));
        return keys;
    }

    internal (IReadOnlyList<SavedProduct> Products, IReadOnlyList<CustomFood> Custom) ReadSearchLibrary()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return (ReadProducts(command, null), ReadCustomFoods(command));
    }

    private static LocalCustomFood[] ReadCustomFoodTransfers(SqliteTransaction transaction)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {CustomFoodColumns} FROM {CustomFoodTable} ORDER BY name COLLATE NOCASE, id;";
        using var rows = command.ExecuteReader();
        var foods = new List<LocalCustomFood>();
        while (rows.Read())
        {
            var snapshot = new CustomFoodSnapshot(rows.GetString(1), rows.GetString(2), TransferNutrition(ReadNutrition(rows, 3, 7)));
            foods.Add(new(rows.GetString(0), snapshot, CustomFoodSyncStorage.ReadIdentity(rows, 8)));
        }
        return foods.ToArray();
    }

    private static CustomFoodImportPlan PlanCustomFoods(SqliteTransaction transaction, IReadOnlyList<CustomFoodTransfer> incoming) =>
        incoming.Count == 0 ? CustomFoodImportPlan.Empty : CustomFoodSyncStorage.Plan(transaction, ReadCustomFoodTransfers(transaction), incoming);

    internal void SaveCustomFood(CustomFood food, bool editing, DiaryEntry? entry = null,
        EntryDestination destination = EntryDestination.Diary)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        WriteCustomFood(transaction, food with { Name = food.Name.Trim(), Serving = food.Serving.Trim() }, editing);
        if (entry is not null)
            Save(db, transaction, entry, destination);
        if (entry is { Id: 0 } && destination == EntryDestination.Diary) CommitFoodLog(transaction, entry.Day, 1);
        else transaction.Commit();
    }

    private static string WriteTransferredCustomFood(SqliteTransaction transaction, CustomFoodChange change)
    {
        var incoming = change.Incoming.Food;
        var nutrition = WindowsBackup.ToNutrition(incoming.Nutrition);
        if (change is { Kind: CustomFoodChangeKind.Update, LocalKey: string key, Local.Serving: string localServing }
            && string.Equals(localServing, incoming.Serving, StringComparison.Ordinal))
        {
            using var command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT nutrition_details FROM {CustomFoodTable} WHERE id = $id;";
            command.Parameters.AddWithValue("$id", key);
            using var row = command.ExecuteReader();
            if (row.Read())
                nutrition = nutrition with { Details = nutrition.Details with { ServingMeasurements = ReadDetails(row, 0).ServingMeasurements } };
        }
        var food = new CustomFood(change.LocalKey ?? Guid.NewGuid().ToString("N"), incoming.Name, incoming.Serving, nutrition);
        WriteCustomFood(transaction, food, editing: change.Kind == CustomFoodChangeKind.Update);
        return food.Id;
    }

    private static void WriteCustomFood(SqliteTransaction transaction, CustomFood food, bool editing)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = editing ? $"""
            UPDATE {CustomFoodTable} SET name = $name, serving = $serving, calories = $calories,
                protein = $protein, carbs = $carbs, fat = $fat, nutrition_details = $details WHERE id = $id;
            """ : $"""
            INSERT INTO {CustomFoodTable} ({CustomFoodValueColumns})
            VALUES ($id, $name, $serving, $calories, $protein, $carbs, $fat, $details);
            """;
        command.Parameters.AddWithValue("$id", food.Id);
        command.Parameters.AddWithValue("$name", food.Name);
        command.Parameters.AddWithValue("$serving", food.Serving);
        BindNutrition(command, food.PerServing);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("This custom food no longer exists.");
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
        return ReadFavoriteState(db, transaction, favorite);
    }

    private static bool? ReadFavoriteState(SqliteConnection db, SqliteTransaction transaction, FoodFavorite favorite)
    {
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
            FavoriteSource.UsdaBranded => (BrandedProductTable, "fdc_id"),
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
