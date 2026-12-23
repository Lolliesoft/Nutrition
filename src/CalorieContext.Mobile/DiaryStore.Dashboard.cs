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

    internal BatchReceipt? CopyYesterdayMeal(DateOnly destination, string meal, IReadOnlyList<DiaryEntry> preview)
    {
        if (destination == DateOnly.MinValue || preview.Count == 0) return null;
        var source = destination.AddDays(-1);
        using var db = Open();
        using var tx = db.BeginTransaction();
        var rows = BatchRows(tx, source).Where(row => row.Food.Meal == meal).ToArray();
        if (!rows.Select(row => row.Food).SequenceEqual(preview)) return null;
        return CommitBatch(tx, new(BatchAction.Copy, rows, destination, meal,
            [], false, new([], []), Volatile.Read(ref swapGeneration)));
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

    internal BatchReceipt? ChangeLoggedFood(DiaryEntry original, LoggedFoodAction action, string? meal = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var snapshot = original with { IsProblemFood = false };
        var row = BatchRows(tx, original.Day).FirstOrDefault(item => item.Food == snapshot);
        if (row == null) return null;
        var operation = action switch
        {
            LoggedFoodAction.Move when !string.IsNullOrWhiteSpace(meal) && meal != original.Meal => BatchAction.Move,
            LoggedFoodAction.Duplicate => BatchAction.Copy,
            LoggedFoodAction.Delete => BatchAction.Delete,
            _ => throw new ArgumentException("Choose another meal.")
        };
        return CommitBatch(tx, new(operation, [row], original.Day, operation == BatchAction.Copy ? original.Meal : meal,
            [], false, new([], []), Volatile.Read(ref swapGeneration)));
    }
}

internal enum LoggedFoodAction { Duplicate, Move, Delete }
