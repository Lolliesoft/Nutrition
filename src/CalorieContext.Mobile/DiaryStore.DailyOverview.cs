using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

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
        var display = ReadDashboardSettings(db, transaction);
        var drafts = ReadDay(db, day, transaction, EntryDestination.Draft);
        var marked = ReadDayFlags(command, display.AdvisorAlerts ? entries.Concat(drafts) : entries);
        var markedEntries = marked.Count == 0 ? entries : entries.Select(entry =>
            ProblemFood.KeyFor(entry) is string key && marked.Contains(key) ? entry with { IsProblemFood = true } : entry).ToArray();
        var schedule = ScheduleFor(db, transaction, day, day)(day);
        var plan = schedule.Effective;
        var targets = plan.Targets;
        var extras = ReadDiaryNutrients(db, transaction);
        var advisor = ReadHealthAdvisorSettings(db, transaction);
        var goals = DailyNutrientTarget.Combine(new ReportStorage(db).ReadGoals(transaction), GoalBaseline.AdvisorLimits(advisor));
        var food = DiaryDaySummary.Create(markedEntries, targets, extras, drafts).WithTargets(goals);
        var streak = ReadStreakVisibility(db, transaction)
            ? ReadStreak(db, transaction, today) : (DiaryStreak?)null;
        var fasting = day == today ? ReadFastingPlan(db, transaction) : null;
        var undo = ReadMealLogUndo(command);
        var yesterday = new HashSet<string>(StringComparer.Ordinal);
        if (day > DateOnly.MinValue)
        {
            command.Parameters.Clear();
            command.CommandText = "SELECT DISTINCT meal FROM entries WHERE day = $yesterday;";
            command.Parameters.AddWithValue("$yesterday", DayKey(day.AddDays(-1)));
            using var reader = command.ExecuteReader();
            while (reader.Read()) yesterday.Add(reader.GetString(0));
        }
        PlanReview? consumed = null, projected = null;
        if (display.AdvisorAlerts && (entries.Count > 0 || drafts.Count > 0))
        {
            // Review the entire selected set once, with no pre-logged portion counted twice.
            consumed = PlanReview.Create(new(entries, [], targets), advisor, marked);
            projected = drafts.Count == 0 ? consumed : PlanReview.Create(new([..entries, ..drafts], [], targets), advisor, marked);
        }
        return new DailyOverview(food, ReadWaterDay(db, transaction, day, plan), streak, fasting,
            ReadDiaryNote(db, transaction, day), ReadMedicationLogs(db, transaction, day))
        {
            CustomWeek = schedule.Week?.Period,
            CustomDay = schedule.Override.HasValue,
            WeeklyBudget = display.WeeklyBudgetButton ? DashboardBudget(db, transaction, schedule) : null,
            TargetUpdate = ReadNotice(db, transaction),
            FirstName = ReadPersonalGoals(db, transaction).FirstName,
            Dashboard = display,
            Activity = new(day, ReadActivityHistory(command, day, day).On(day),
                SavedActivityDay.From(ReadWorkoutHistory(command, day, day).Entries)),
            ScanReminders = ReadScanReminders(command),
            YesterdayMeals = yesterday,
            ConsumedReview = consumed,
            ProjectedReview = projected,
            Undo = undo?.Day == day ? undo : null,
            PlannedEnergy = drafts.Count == 0 ? null : DiaryMeal.PlanEnergy(drafts),
            Projection = drafts.Count == 0 ? null : DiaryDaySummary.Totals([..entries, ..drafts], targets, extras).WithTargets(goals)
        };
    }

    internal HealthOverview ReadHealthOverview(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var end = DiaryWeek.ClampEnd(day);
        var range = ReadDiaryRange(db, transaction, DiaryWeek.FirstDay(end), end);
        var entries = range.Where(item => item.Day == day).ToArray();
        var week = BuildWeek(db, transaction, end, range);
        var weights = week.CheckIns.Weights.ToDictionary(weight => weight.Day);
        var minutes = week.CheckIns.ActivityDays.ToDictionary(activity => activity.Day, activity => activity.Minutes);
        var history = week.Days.Reverse().Where(item => item.Date <= day)
            .Select(item => new HealthHistoryDay(item.Date, item.Calories.EntryCount,
                weights.GetValueOrDefault(item.Date), minutes.GetValueOrDefault(item.Date)))
            .Where(item => item.HasRecords).ToArray();
        var advisor = ReadHealthAdvisorSettings(db, transaction);
        var carbs = new NutrientGoal(AdvisorNutrient.MealCarbs, week.Days.First(item => item.Date == day).Plan.Targets.Carbs);
        var nutrients = NutrientGoal.ForAdvisor(advisor).Append(carbs)
            .Select(goal => (goal, LoggedNutrient.ForDay(entries, goal.Nutrient))).ToArray();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var layout = ReadOverviewSettings(command);
        var marked = ReadProblemFoods(command).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var reviews = PlanReview.Create(new(entries, [], week.Days.First(item => item.Date == day).Plan.Targets), advisor, marked);
        var appointments = HealthSchedule.Occurrences(ReadHealthEvents(command), new(day, day), TimeZoneInfo.Local)
            .Select(item => $"{item.TimeLabel} · {item.Title}").ToArray();
        return new HealthOverview(entries.Length, advisor, history, nutrients)
        {
            Layout = layout, Checks = reviews, Appointments = appointments,
            MedicationLogs = ReadMedicationLogs(db, transaction, day).Count, ActiveMinutes = minutes.GetValueOrDefault(day),
            Entries = entries, Biometrics = ReadBiometrics(db, transaction, day, 7)
        };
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

    // Startup only needs flags for foods visible on this date. Query by indexed key
    // instead of reading and sorting every name in the user's problem-food library.
    private static HashSet<string> ReadDayFlags(SqliteCommand command, IEnumerable<DiaryEntry> foods)
    {
        var flags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var keys in foods.Select(ProblemFood.KeyFor).OfType<string>().Distinct(StringComparer.Ordinal).Chunk(128))
        {
            command.Parameters.Clear();
            var names = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                command.Parameters.AddWithValue(names[i] = $"$k{i}", keys[i]);
            command.CommandText = $"SELECT food_key FROM main.{ProblemFoodsTable} WHERE food_key IN ({string.Join(',', names)});";
            using var rows = command.ExecuteReader();
            while (rows.Read()) flags.Add(rows.GetString(0));
        }
        command.Parameters.Clear();
        return flags;
    }

    private static DiaryStreak ReadStreak(SqliteConnection db, SqliteTransaction transaction, DateOnly today,
        Dictionary<int, DateOnly>? firstMilestones = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT DISTINCT day FROM entries WHERE day <= $today ORDER BY day;";
        command.Parameters.AddWithValue("$today", DayKey(today));
        using var rows = command.ExecuteReader();
        return DiaryStreak.FromOrderedDays(Dates(), today, firstMilestones);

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
        WriteNumberSetting(db, null, key, value);
    }

    private static void WriteNumberSetting(SqliteConnection db, SqliteTransaction? transaction, string key, int? value)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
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
