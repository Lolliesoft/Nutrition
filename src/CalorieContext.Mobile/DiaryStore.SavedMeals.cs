using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record SavedMeal(long Id, string Name, string SourceMeal, int FoodCount)
{
    internal const int MaxNameLength = 80;

    public string FoodCountText => FoodCount == 1 ? "1 food" : $"{FoodCount:N0} foods";
}

internal sealed partial class DiaryStore
{
    private static void CreateSavedMealTables(SqliteCommand command)
    {
        command.CommandText = """
            CREATE TABLE saved_meals (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                source_meal TEXT NOT NULL
            );
            CREATE TABLE saved_meal_items (
                meal_id INTEGER NOT NULL REFERENCES saved_meals(id) ON DELETE CASCADE,
                position INTEGER NOT NULL,
                name TEXT NOT NULL,
                grams REAL,
                food_id INTEGER,
                calories REAL,
                protein REAL,
                carbs REAL,
                fat REAL,
                serving TEXT,
                quantity REAL,
                nutrition_details TEXT,
                PRIMARY KEY (meal_id, position)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<SavedMeal> ReadSavedMeals()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT meals.id, meals.name, meals.source_meal, COUNT(*)
            FROM saved_meals AS meals JOIN saved_meal_items AS items ON items.meal_id = meals.id
            GROUP BY meals.id, meals.name, meals.source_meal
            ORDER BY meals.name, meals.id;
            """;
        using var rows = command.ExecuteReader();
        var meals = new List<SavedMeal>();
        while (rows.Read())
            meals.Add(new SavedMeal(rows.GetInt64(0), rows.GetString(1), rows.GetString(2), rows.GetInt32(3)));
        return meals;
    }

    internal void SaveMeal(DateOnly day, string meal, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > SavedMeal.MaxNameLength)
            throw new ArgumentException($"Enter a meal name of 1 to {SavedMeal.MaxNameLength} characters.", nameof(name));

        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var add = db.CreateCommand();
        add.Transaction = transaction;
        add.CommandText = """
            INSERT INTO saved_meals (name, source_meal) VALUES ($name, $meal)
            ON CONFLICT (name) DO NOTHING RETURNING id;
            """;
        add.Parameters.AddWithValue("$name", name);
        add.Parameters.AddWithValue("$meal", meal);
        if (add.ExecuteScalar() is not long id)
            throw new InvalidOperationException("A saved meal already has that name.");

        using var snapshot = db.CreateCommand();
        snapshot.Transaction = transaction;
        snapshot.CommandText = $"""
            INSERT INTO saved_meal_items (meal_id, position, {FoodColumns})
            SELECT $id, id, {FoodColumns} FROM entries WHERE day = $day AND meal = $meal;
            """;
        snapshot.Parameters.AddWithValue("$id", id);
        snapshot.Parameters.AddWithValue("$day", DayKey(day));
        snapshot.Parameters.AddWithValue("$meal", meal);
        if (snapshot.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("There are no foods to save in that meal.");
        transaction.Commit();
    }

    internal IReadOnlyList<DiaryEntry> ReadSavedMealEntries(SavedMeal meal, DateOnly day)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"""
            SELECT 0, $day, $meal, {FoodColumns}
            FROM saved_meal_items WHERE meal_id = $id ORDER BY position;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.Parameters.AddWithValue("$meal", meal.SourceMeal);
        command.Parameters.AddWithValue("$id", meal.Id);
        return ReadEntries(command);
    }

    internal void AddSavedMeal(long id, DateOnly day, string meal, EntryDestination destination = EntryDestination.Diary)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"""
            INSERT INTO {EntryTable(destination)} (day, meal, {FoodColumns})
            SELECT $day, $meal, {FoodColumns} FROM saved_meal_items WHERE meal_id = $id ORDER BY position;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.Parameters.AddWithValue("$meal", meal);
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This saved meal is no longer available.");
    }

    internal void DeleteSavedMeal(long id)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM saved_meals WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }
}
