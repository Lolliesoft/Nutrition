using Microsoft.Data.Sqlite;
using static NutritionDiary.Wpf.DiaryEntryStorage;

namespace NutritionDiary.Wpf;

internal sealed record SavedMeal(long Id, string Name, string SourceMeal);

internal sealed record SavedMealItem(string Name, string Serving, double Quantity, Nutrients Nutrition,
    long? FoodId, string? FoodKind)
{
    public double? Calories => Nutrition.Calories;
}

public sealed partial class Store
{
    void CreateSavedMealTables() => Execute(local, $"""
        CREATE TABLE IF NOT EXISTS saved_meals(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL COLLATE NOCASE UNIQUE,
            source_meal TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS saved_meal_items(
            meal_id INTEGER NOT NULL REFERENCES saved_meals(id) ON DELETE CASCADE,
            position INTEGER NOT NULL,
            name TEXT NOT NULL, serving TEXT NOT NULL, quantity REAL NOT NULL CHECK(quantity>0),
            {Defs}, food_id INTEGER, food_kind TEXT,
            PRIMARY KEY(meal_id, position)
        );
        """);

    internal List<SavedMeal> SavedMeals()
    {
        using var command = Cmd(local, "SELECT id,name,source_meal FROM saved_meals ORDER BY name");
        using var rows = command.ExecuteReader();
        var meals = new List<SavedMeal>();
        while (rows.Read()) meals.Add(new(rows.GetInt64(0), rows.GetString(1), rows.GetString(2)));
        return meals;
    }

    internal List<SavedMealItem> SavedMealItems(long mealId, SqliteTransaction? transaction = null)
    {
        using var command = Cmd(local, $"""
            SELECT name,serving,quantity,{Fields},food_id,food_kind,{HealthSnapshotFields}
            FROM saved_meal_items WHERE meal_id=$mealId ORDER BY position
            """, ("$mealId", mealId));
        command.Transaction = transaction;
        using var rows = command.ExecuteReader();
        var items = new List<SavedMealItem>();
        while (rows.Read())
        {
            items.Add(new(rows.GetString(0), rows.GetString(1), rows.GetDouble(2), ReadNutritionSnapshot(rows, 3, 15),
                rows.IsDBNull(13) ? null : rows.GetInt64(13), rows.IsDBNull(14) ? null : rows.GetString(14)));
        }
        return items;
    }

    internal long SaveMeal(string day, string meal, string name)
    {
        using var transaction = local.BeginTransaction();
        using var insert = Cmd(local, """
            INSERT INTO saved_meals(name,source_meal) VALUES($name,$meal)
            ON CONFLICT(name) DO NOTHING RETURNING id
            """, ("$name", MealName(name)), ("$meal", meal));
        insert.Transaction = transaction;
        if (insert.ExecuteScalar() is not long id)
            throw new InvalidOperationException("A saved meal already has that name.");

        using var snapshot = Cmd(local, $"""
            INSERT INTO saved_meal_items(meal_id,position,name,serving,quantity,{Fields},food_id,food_kind,{HealthSnapshotFields})
            SELECT $id,id,name,serving,quantity,{Fields},food_id,food_kind,{HealthSnapshotFields}
            FROM entries WHERE day=$day AND meal=$meal
            """, ("$id", id), ("$day", day), ("$meal", meal));
        snapshot.Transaction = transaction;
        if (snapshot.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("There are no foods to save in that meal.");
        transaction.Commit();
        return id;
    }

    internal int AddSavedMeal(long mealId, string day, string destination, double portions)
    {
        using var transaction = local.BeginTransaction();
        var entries = SavedMealPortions(mealId, day, destination, portions, transaction);
        foreach (var entry in entries) InsertEntry(transaction, entry);
        transaction.Commit();
        return entries.Count;
    }

    private List<DiaryEntry> SavedMealPortions(long mealId, string day, string destination, double portions,
        SqliteTransaction transaction)
    {
        if (!double.IsFinite(portions) || portions <= 0)
            throw new ArgumentException("Enter a positive number of portions.");

        var items = SavedMealItems(mealId, transaction);
        if (items.Count == 0) throw new InvalidOperationException("This saved meal is no longer available.");
        var entries = new List<DiaryEntry>(items.Count);
        foreach (var item in items)
        {
            var quantity = item.Quantity * portions;
            var nutrition = item.Nutrition.Scale(portions);
            if (!double.IsFinite(quantity) || quantity <= 0 ||
                !nutrition.IsFinite)
                throw new ArgumentException("Enter a number of portions that keeps all food quantities and nutrients in range.");

            entries.Add(new(0, day, destination, item.Name, item.Serving, quantity, nutrition)
            {
                FoodId = item.FoodId,
                FoodKind = item.FoodKind
            });
        }
        return entries;
    }

    internal void RenameSavedMeal(long id, string name)
    {
        try
        {
            if (Execute(local, "UPDATE saved_meals SET name=$name WHERE id=$id", ("$name", MealName(name)), ("$id", id)) == 0)
                throw new InvalidOperationException("This saved meal is no longer available.");
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
        {
            throw new InvalidOperationException("A saved meal already has that name.", ex);
        }
    }

    internal void DeleteSavedMeal(long id) => Execute(local, "DELETE FROM saved_meals WHERE id=$id", ("$id", id));

    static string MealName(string name) => string.IsNullOrWhiteSpace(name)
        ? throw new ArgumentException("Enter a name for the saved meal.") : name.Trim();
}
