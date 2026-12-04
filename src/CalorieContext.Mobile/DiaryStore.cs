using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class DiaryStore(string databasePath)
{
    private readonly string connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();

    internal IReadOnlyList<DiaryEntry> ReadDay(DateOnly day)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT id, meal, name, grams, food_id, calories, protein, carbs, fat
            FROM entries WHERE day = $day ORDER BY id;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        using var reader = command.ExecuteReader();
        var entries = new List<DiaryEntry>();
        while (reader.Read())
        {
            entries.Add(new DiaryEntry(reader.GetInt64(0), day, reader.GetString(1), reader.GetString(2),
                Amount(reader, 3), reader.IsDBNull(4) ? null : reader.GetInt32(4),
                new Nutrition(reader.GetDouble(5), Amount(reader, 6), Amount(reader, 7), Amount(reader, 8))));
        }
        return entries;
    }

    internal void Save(DiaryEntry entry)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = entry.Id == 0 ? """
            INSERT INTO entries (day, meal, name, grams, food_id, calories, protein, carbs, fat)
            VALUES ($day, $meal, $name, $grams, $food, $calories, $protein, $carbs, $fat);
            """ : """
            UPDATE entries SET meal = $meal, name = $name, grams = $grams, food_id = $food,
                calories = $calories, protein = $protein, carbs = $carbs, fat = $fat
            WHERE id = $id AND day = $day;
            """;
        if (entry.Id != 0)
            command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        command.Parameters.AddWithValue("$meal", entry.Meal);
        command.Parameters.AddWithValue("$name", entry.Name);
        command.Parameters.AddWithValue("$grams", (object?)entry.Grams ?? DBNull.Value);
        command.Parameters.AddWithValue("$food", (object?)entry.FoodId ?? DBNull.Value);
        command.Parameters.AddWithValue("$calories", entry.Nutrition.Calories);
        command.Parameters.AddWithValue("$protein", (object?)entry.Nutrition.Protein ?? DBNull.Value);
        command.Parameters.AddWithValue("$carbs", (object?)entry.Nutrition.Carbs ?? DBNull.Value);
        command.Parameters.AddWithValue("$fat", (object?)entry.Nutrition.Fat ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    internal void Delete(DiaryEntry entry)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM entries WHERE id = $id AND day = $day;";
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        try
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS entries (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    day TEXT NOT NULL,
                    meal TEXT NOT NULL,
                    name TEXT NOT NULL,
                    grams REAL,
                    food_id INTEGER,
                    calories REAL NOT NULL,
                    protein REAL,
                    carbs REAL,
                    fat REAL
                );
                CREATE INDEX IF NOT EXISTS entries_day ON entries(day);
                """;
            command.ExecuteNonQuery();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static double? Amount(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetDouble(column);
}
