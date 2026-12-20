using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

// A monthly comparison only needs daily sums. Avoid loading food names, attachments or full diary objects.
internal static class MonthlyFoodStorage
{
    private const string WindowsSaved = "meal_plan_comparison_totals";
    private static readonly string Totals = string.Join(", ", new[] { "calories", "protein", "carbs", "fat" }
        .Select(field => $"CASE WHEN count({field})=count(*) AND min({field})>=0 THEN sum({field}) END"));

    internal static void RecordWindowsPlan(SqliteTransaction tx, string day)
    {
        // Create this optional table lazily to keep older Windows diaries readable.
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {WindowsSaved} (
                day TEXT PRIMARY KEY, calories REAL, protein REAL, carbs REAL, fat REAL
            ) WITHOUT ROWID;
            INSERT OR IGNORE INTO {WindowsSaved}(day,calories,protein,carbs,fat)
            SELECT day,{Totals} FROM meal_plan_entries WHERE day=$day GROUP BY day;
            """;
        cmd.Parameters.AddWithValue("$day", day);
        cmd.ExecuteNonQuery();
    }

    internal static NutritionComparison Read(SqliteTransaction tx, MonthWindow window, bool android,
        Func<DateOnly, ScheduledValues> targets, IReadOnlyDictionary<DateOnly, long> water)
    {
        var start = window.Previous ?? window.Start;
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT 1 FROM sqlite_master WHERE type='table' AND name='{WindowsSaved}'";
        var saved = android ? ReadDays("plan_reference_entries") :
            cmd.ExecuteScalar() != null ? ReadDays(WindowsSaved) : new Dictionary<DateOnly, ScheduledMacros>();
        var drafts = ReadDays(android ? "planned_entries" : "meal_plan_entries");
        var logs = ReadDays("entries");
        var days = new List<NutritionDate>();
        for (int i = start.DayNumber; i <= window.End.DayNumber; i++)
        {
            var date = DateOnly.FromDayNumber(i);
            bool hasSaved = saved.TryGetValue(date, out var plan);
            days.Add(new(date, logs.GetValueOrDefault(date), plan ?? drafts.GetValueOrDefault(date),
                hasSaved, targets(date), water.TryGetValue(date, out long ml) && ml > 0 ? ml : null));
        }
        return NutritionComparison.Create(window, days);

        Dictionary<DateOnly, ScheduledMacros> ReadDays(string table)
        {
            cmd.CommandText = $"SELECT day,{Totals} FROM {table} WHERE day BETWEEN $first AND $last GROUP BY day";
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$first", start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$last", window.End.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            using var reader = cmd.ExecuteReader();
            var result = new Dictionary<DateOnly, ScheduledMacros>();
            double? Value(int i)
            {
                if (reader.IsDBNull(i)) return null;
                double n = reader.GetDouble(i);
                return double.IsFinite(n) ? n : null;
            }
            while (reader.Read())
                result.Add(DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    new(Value(1), Value(2), Value(3), Value(4)));
            return result;
        }
    }
}
