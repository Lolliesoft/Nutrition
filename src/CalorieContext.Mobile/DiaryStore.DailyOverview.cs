using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string StreakKey = "show_diary_streak";

    internal DailyOverview ReadDailyOverview(DateOnly day, DateOnly today)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var entries = ReadDay(db, day, transaction);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var marked = ReadProblemFoods(command).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var markedEntries = marked.Count == 0 ? entries : entries.Select(entry =>
            ProblemFood.KeyFor(entry) is string key && marked.Contains(key) ? entry with { IsProblemFood = true } : entry).ToArray();
        var targets = DiaryTargets.Read(db, transaction);
        var extras = ReadDiaryNutrients(db, transaction);
        var drafts = ReadDay(db, day, transaction, EntryDestination.Draft);
        var food = DiaryDaySummary.Create(markedEntries, targets, extras, drafts);
        var streak = ReadStreakVisibility(db, transaction)
            ? ReadStreak(db, transaction, today) : (DiaryStreak?)null;
        var fasting = day == today ? ReadFastingPlan(db, transaction) : null;
        return new DailyOverview(food, ReadWaterDay(db, transaction, day), streak, fasting,
            ReadDiaryNote(db, transaction, day), ReadMedicationLogs(db, transaction, day))
        {
            Projection = drafts.Count == 0 ? null : DiaryDaySummary.Create([..entries, ..drafts], targets, extras)
        };
    }

    internal HealthOverview ReadHealthOverview(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var entries = ReadDay(db, day, transaction);
        var week = ReadWeek(db, transaction, day);
        var weights = week.CheckIns.Weights.ToDictionary(weight => weight.Day);
        var minutes = week.CheckIns.ActivityDays.ToDictionary(activity => activity.Day, activity => activity.Minutes);
        var history = week.Days.Reverse().Where(item => item.Date <= day)
            .Select(item => new HealthHistoryDay(item.Date, item.Calories.EntryCount,
                weights.GetValueOrDefault(item.Date), minutes.GetValueOrDefault(item.Date)))
            .Where(item => item.HasRecords).ToArray();
        var advisor = ReadHealthAdvisorSettings(db, transaction);
        var carbs = new NutrientGoal(AdvisorNutrient.MealCarbs, DiaryTargets.Read(db, transaction).Carbs);
        var nutrients = NutrientGoal.ForAdvisor(advisor).Append(carbs)
            .Select(goal => (goal, LoggedNutrient.ForDay(entries, goal.Nutrient))).ToArray();
        return new HealthOverview(entries.Count, advisor, history, nutrients);
    }

    internal NutrientTrendReport ReadNutrientTrends(DateOnly end)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var first = NutrientTrendReport.FirstDay(end, NutrientTrendReport.LongPeriod);
        return NutrientTrendReport.Create(end, ReadHealthAdvisorSettings(db, transaction),
            ReadDiaryRange(db, transaction, first, end));
    }

    internal bool IsStreakVisible()
    {
        using var db = Open();
        return ReadStreakVisibility(db, null);
    }

    internal void SetStreakVisible(bool show) => SaveNumberSetting(StreakKey, show ? 1 : 0);

    private static bool ReadStreakVisibility(SqliteConnection db, SqliteTransaction? transaction) =>
        (ReadNumberSetting(db, transaction, StreakKey) ?? 1) == 1;

    private static DiaryStreak ReadStreak(SqliteConnection db, SqliteTransaction transaction, DateOnly today)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT DISTINCT day FROM entries WHERE day <= $today ORDER BY day;";
        command.Parameters.AddWithValue("$today", DayKey(today));
        using var rows = command.ExecuteReader();
        return DiaryStreak.FromOrderedDays(Dates(), today);

        IEnumerable<DateOnly> Dates()
        {
            while (rows.Read())
                yield return ReadDayKey(rows.GetString(0));
        }
    }

    private static double? ReadNumberSetting(SqliteConnection db, SqliteTransaction? transaction, string key)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM settings WHERE key = $key AND typeof(value) IN ('integer', 'real');";
        command.Parameters.AddWithValue("$key", key);
        using var row = command.ExecuteReader();
        return row.Read() ? row.GetDouble(0) : null;
    }

    private void SaveNumberSetting(string key, int? value)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$key", key);
        if (value is int amount)
        {
            command.CommandText = """
                INSERT INTO settings (key, value) VALUES ($key, $value)
                ON CONFLICT (key) DO UPDATE SET value = excluded.value;
                """;
            command.Parameters.AddWithValue("$value", amount);
        }
        else
        {
            command.CommandText = "DELETE FROM settings WHERE key = $key;";
        }
        command.ExecuteNonQuery();
    }
}
