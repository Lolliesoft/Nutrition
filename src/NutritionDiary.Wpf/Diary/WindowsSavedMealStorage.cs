using System.IO;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static NutritionDiary.Wpf.DiaryEntryStorage;

namespace NutritionDiary.Wpf;

internal sealed record SavedMealItem(string Name, string Serving, double Quantity, Nutrients Nutrition,
    long? FoodId, string? FoodKind)
{
    public double? Calories => Nutrition.Calories;
}

internal static class WindowsSavedMealStorage
{
    private const string ItemFields = "name,serving,quantity," + Fields + ",food_id,food_kind," + HealthSnapshotFields;

    internal static void EnsureSchema(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS saved_meals(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                source_meal TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS saved_meal_items(
                meal_id INTEGER NOT NULL REFERENCES saved_meals(id) ON DELETE CASCADE,
                position INTEGER NOT NULL,
                name TEXT NOT NULL, serving TEXT NOT NULL, quantity REAL NOT NULL CHECK(quantity>0),
                {WindowsCustomFoodStorage.NutritionDefinitions}, food_id INTEGER, food_kind TEXT,
                added_sugars REAL, oxalate REAL, potassium REAL, phosphorus REAL, nutrient_sources TEXT, additional_nutrients TEXT,
                PRIMARY KEY(meal_id, position)
            );
            """;
        command.ExecuteNonQuery();
        command.CommandText = "SELECT name FROM pragma_table_info('saved_meal_items');";
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var rows = command.ExecuteReader())
            while (rows.Read()) columns.Add(rows.GetString(0));
        foreach (var (name, type) in new (string, string)[]
        {
            ("added_sugars", "REAL"), ("oxalate", "REAL"), ("potassium", "REAL"), ("phosphorus", "REAL"),
            ("nutrient_sources", "TEXT"), ("additional_nutrients", "TEXT")
        })
        {
            if (columns.Contains(name)) continue;
            command.CommandText = $"ALTER TABLE saved_meal_items ADD COLUMN {name} {type};";
            command.ExecuteNonQuery();
        }
        SavedMealSyncStorage.EnsureSchema(command);
    }

    internal static List<SavedMealItem> ReadItems(SqliteConnection db, SqliteTransaction? transaction, long mealId)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {ItemFields} FROM saved_meal_items WHERE meal_id=$id ORDER BY position;";
        command.Parameters.AddWithValue("$id", mealId);
        using var rows = command.ExecuteReader();
        var items = new List<SavedMealItem>();
        while (rows.Read()) items.Add(ReadItem(rows, 0));
        return items;
    }

    internal static LocalSavedMeal[] ReadForTransfer(SqliteTransaction transaction)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        string fields = string.Join(",", ItemFields.Split(',').Select(field => "i." + field));
        command.CommandText = $"""
            SELECT m.id,m.name,m.source_meal,m.transfer_id,m.transfer_revision,m.transfer_snapshot,i.position,{fields}
            FROM saved_meals m LEFT JOIN saved_meal_items i ON i.meal_id=m.id
            ORDER BY m.name COLLATE NOCASE,m.id,i.position;
            """;
        using var rows = command.ExecuteReader();
        var meals = new Dictionary<long, (string Name, string Group, LibraryTransferIdentity? Identity, List<SavedMealTransferFood> Foods)>();
        while (rows.Read())
        {
            long id = rows.GetInt64(0);
            if (!meals.TryGetValue(id, out var meal))
            {
                meal = (rows.GetString(1), rows.GetString(2), LibraryTransferRevisions.ReadIdentity(rows, 3), []);
                meals.Add(id, meal);
            }
            if (!rows.IsDBNull(6)) meal.Foods.Add(TransferFood(ReadItem(rows, 7)));
        }
        return meals.Select(item => new LocalSavedMeal(item.Key,
            new(item.Value.Name, item.Value.Group, item.Value.Foods.ToArray()), item.Value.Identity)).ToArray();
    }

    internal static SavedMealImportPlan Plan(SqliteTransaction transaction, IReadOnlyList<SavedMealTransfer> incoming) =>
        incoming.Count == 0 ? SavedMealImportPlan.Empty : SavedMealSyncStorage.Plan(transaction, ReadForTransfer(transaction), incoming);

    internal static long WriteTransfer(SqliteTransaction transaction, SavedMealChange change)
    {
        var meal = change.Incoming.Meal;
        var db = transaction.Connection!;
        using var header = db.CreateCommand();
        header.Transaction = transaction;
        header.CommandText = change.LocalId.HasValue
            ? "UPDATE saved_meals SET name=$name,source_meal=$group WHERE id=$id RETURNING id;"
            : "INSERT INTO saved_meals(name,source_meal) VALUES($name,$group) RETURNING id;";
        header.Parameters.AddWithValue("$name", change.DestinationName);
        header.Parameters.AddWithValue("$group", meal.SourceMeal);
        if (change.LocalId is long existing)
            header.Parameters.AddWithValue("$id", existing);
        if (header.ExecuteScalar() is not long id)
            throw new InvalidDataException("This saved meal is no longer available.");

        if (change.Local?.Foods.SequenceEqual(meal.Foods) == true)
            return id;

        var previous = new Dictionary<SavedMealTransferFood, Queue<SavedMealItem>>();
        if (change.LocalId.HasValue)
        {
            previous = ReadItems(db, transaction, id).GroupBy(TransferFood)
                .ToDictionary(group => group.Key, group => new Queue<SavedMealItem>(group));
            using var remove = db.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM saved_meal_items WHERE meal_id=$id;";
            remove.Parameters.AddWithValue("$id", id);
            remove.ExecuteNonQuery();
        }

        using var insert = db.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = $"""
            INSERT INTO saved_meal_items(meal_id,position,{ItemFields})
            VALUES($id,$position,$name,$serving,$quantity,{Params},$food,$kind,{HealthSnapshotParams});
            """;
        for (int position = 0; position < meal.Foods.Length; position++)
        {
            var food = meal.Foods[position];
            var item = previous.TryGetValue(food, out var matches) && matches.TryDequeue(out var local)
                ? local : new SavedMealItem(food.Name, food.Serving ?? SavedMealTransferFood.UnspecifiedPortion, food.Quantity ?? 1,
                    AndroidDiaryImport.FromTransferNutrition(food.Nutrition) with { Oxalate = food.Oxalate }, null, null);
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$position", position);
            insert.Parameters.AddWithValue("$name", item.Name);
            insert.Parameters.AddWithValue("$serving", item.Serving);
            insert.Parameters.AddWithValue("$quantity", item.Quantity);
            insert.Parameters.AddWithValue("$food", (object?)item.FoodId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$kind", (object?)item.FoodKind ?? DBNull.Value);
            AddNutrition(insert, item.Nutrition);
            AddHealthSnapshot(insert, item.Nutrition);
            insert.ExecuteNonQuery();
        }
        return id;
    }

    private static SavedMealItem ReadItem(SqliteDataReader row, int first) =>
        new(row.GetString(first), row.GetString(first + 1), row.GetDouble(first + 2), ReadNutritionSnapshot(row, first + 3, first + 15),
            row.IsDBNull(first + 13) ? null : row.GetInt64(first + 13), row.IsDBNull(first + 14) ? null : row.GetString(first + 14));

    private static SavedMealTransferFood TransferFood(SavedMealItem item) => SavedMealTransferFood.Create(item.Name, item.Serving,
        item.Quantity, AndroidDiaryImport.Snapshot(item.Nutrition), item.Nutrition.Oxalate);
}
