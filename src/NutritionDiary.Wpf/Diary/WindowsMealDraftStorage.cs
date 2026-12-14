using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static NutritionDiary.Wpf.DiaryEntryStorage;

namespace NutritionDiary.Wpf;

internal static class WindowsMealDraftStorage
{
    internal const string Table = "meal_plan_entries";

    internal static void EnsureSchema(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {Table} (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL, meal TEXT NOT NULL, name TEXT NOT NULL, serving TEXT NOT NULL,
                quantity REAL NOT NULL CHECK(quantity > 0), {WindowsCustomFoodStorage.NutritionDefinitions},
                food_id INTEGER, food_kind TEXT, added_sugars REAL, oxalate REAL, potassium REAL, phosphorus REAL,
                nutrient_sources TEXT, additional_nutrients TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_meal_plan_day ON {Table}(day);
            """;
        command.ExecuteNonQuery();
        command.CommandText = $"SELECT name FROM pragma_table_info('{Table}');";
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
            command.CommandText = $"ALTER TABLE {Table} ADD COLUMN {name} {type};";
            command.ExecuteNonQuery();
        }
        MealDraftSyncStorage.EnsureSchema(command);
    }

    internal static Dictionary<DateOnly, MealDraftSnapshot> Read(SqliteTransaction transaction, DateOnly from, DateOnly through) =>
        MealDraftSyncStorage.ReadDrafts(transaction, Table, EntryFields, from, through, row =>
        {
            var entry = ReadEntry(row);
            return (DateOnly.ParseExact(entry.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture), Snapshot(entry));
        });

    internal static void Write(SqliteTransaction transaction, MealDraftSnapshot draft)
    {
        string day = ReportRange.Key(draft.Day);
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$day", day);
        command.CommandText = $"SELECT {EntryFields} FROM {Table} WHERE day=$day ORDER BY id;";
        var entries = new List<DiaryEntry>();
        using (var rows = command.ExecuteReader())
            while (rows.Read()) entries.Add(ReadEntry(rows));
        var previous = entries.GroupBy(Snapshot).ToDictionary(group => group.Key, group => new Queue<DiaryEntry>(group));
        command.CommandText = $"DELETE FROM {Table} WHERE day=$day;";
        command.ExecuteNonQuery();

        foreach (var item in draft.Foods)
        {
            var food = item.Food;
            var entry = previous.TryGetValue(item, out var matches) && matches.TryDequeue(out var local) ? local
                : new DiaryEntry(0, day, item.Meal, food.Name, food.Serving ?? SavedMealTransferFood.UnspecifiedPortion, food.Quantity ?? 1,
                    AndroidDiaryImport.FromTransferNutrition(food.Nutrition) with { Oxalate = food.Oxalate });
            InsertEntry(transaction, entry, Table);
        }
    }

    private static MealDraftFood Snapshot(DiaryEntry entry) => new(entry.Meal, SavedMealTransferFood.Create(entry.Name,
        entry.Serving, entry.Quantity, AndroidDiaryImport.Snapshot(entry.Nutrition), entry.Nutrition.Oxalate));
}
