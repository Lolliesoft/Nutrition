using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal DashboardSettings ReadDashboardSettings()
    {
        using var db = Open();
        return ReadDashboardSettings(db, null);
    }

    private static DashboardSettings ReadDashboardSettings(SqliteConnection db, SqliteTransaction? transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM settings WHERE key = 'dashboard_display';";
        try
        {
            if (command.ExecuteScalar() is string json &&
                JsonSerializer.Deserialize(json, DiaryJsonContext.Default.DashboardSettings) is { IsValid: true } settings)
                return settings.UpgradeShortcuts();
        }
        catch (JsonException) { /* A damaged display preference must not hide the diary. */ }
        return new();
    }

    internal void SaveDashboardSettings(DashboardSettings settings)
    {
        if (!settings.IsValid) throw new ArgumentException("Invalid Dashboard preferences.", nameof(settings));
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO settings (key, value) VALUES ('dashboard_display', $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(settings, DiaryJsonContext.Default.DashboardSettings));
        command.ExecuteNonQuery();
    }

    internal bool CopyYesterdayMeal(DateOnly destination, string meal, IReadOnlyList<DiaryEntry> preview)
    {
        if (destination == DateOnly.MinValue || preview.Count == 0) return false;
        var source = destination.AddDays(-1);
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (!ReadDay(db, source, tx).Where(item => item.Meal == meal).SequenceEqual(preview))
            return false;
        // Copy the original nutrition snapshot without inheriting a sync identity or reservation.
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"""
            INSERT INTO entries (day, meal, {FoodColumns})
            SELECT $day, meal, {FoodColumns} FROM entries WHERE day = $source AND meal = $meal ORDER BY id;
            """;
        command.Parameters.AddWithValue("$day", DayKey(destination));
        command.Parameters.AddWithValue("$source", DayKey(source));
        command.Parameters.AddWithValue("$meal", meal);
        if (command.ExecuteNonQuery() != preview.Count) return false;
        CommitFoodLog(tx, destination, preview.Count);
        return true;
    }

    internal void FavoritePortion(DiaryEntry entry)
    {
        // A manual item or a deleted library source needs a reusable serving of its own.
        var details = entry.Nutrition.Details with
        {
            RecipeId = null, CustomFoodId = null, ProductSource = null, ServingMeasurements = null
        };
        var portion = new CustomFood(Guid.NewGuid().ToString("N"), entry.Name, entry.PortionDescription ?? "1 serving",
            entry.Nutrition with { Details = details });
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {CustomFoodValueColumns} FROM {CustomFoodTable} WHERE name = $name AND serving = $serving;";
        command.Parameters.AddWithValue("$name", portion.Name);
        command.Parameters.AddWithValue("$serving", portion.Serving);
        string? existing = null;
        using (var rows = command.ExecuteReader())
            while (rows.Read())
                if (ReadNutrition(rows, 3, 7) == portion.PerServing) { existing = rows.GetString(0); break; }
        if (existing is null) WriteCustomFood(transaction, portion, editing: false);
        WriteFavorite(db, transaction, FoodFavorite.ForCustom(existing ?? portion.Id), true);
        transaction.Commit();
    }

    internal bool ChangeLoggedFood(DiaryEntry original, LoggedFoodAction action, string? meal = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (!ReadDay(db, original.Day, tx).Contains(original with { IsProblemFood = false }))
            return false;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = action switch
        {
            LoggedFoodAction.Move when !string.IsNullOrWhiteSpace(meal) && meal != original.Meal =>
                "UPDATE entries SET meal = $meal WHERE id = $id AND day = $day;",
            LoggedFoodAction.Duplicate => $"""
                INSERT INTO entries (day, meal, {FoodColumns})
                SELECT day, meal, {FoodColumns} FROM entries WHERE id = $id AND day = $day;
                """,
            LoggedFoodAction.Delete => "DELETE FROM entries WHERE id = $id AND day = $day;",
            _ => throw new ArgumentException("Choose another meal.")
        };
        if (action == LoggedFoodAction.Move) command.Parameters.AddWithValue("$meal", meal!);
        command.Parameters.AddWithValue("$id", original.Id);
        command.Parameters.AddWithValue("$day", DayKey(original.Day));
        if (command.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        return true;
    }
}

internal enum LoggedFoodAction { Duplicate, Move, Delete }
