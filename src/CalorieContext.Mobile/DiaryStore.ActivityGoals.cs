using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string AllowanceDayPrefix = "allowance_goal_";
    private const string WorkoutDayPrefix = "workout_goal_";
    private const string ActivityDayPrefix = "activity_goal_";

    internal ActivityGoals ReadActivityGoals(DateOnly? date = null)
    {
        var day = date ?? PlanDay();
        return ReadActivityHistory(day, day).On(day);
    }

    internal ActivityGoalHistory ReadActivityHistory(DateOnly? first = null, DateOnly? last = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        return ReadActivityHistory(command, first ?? DateOnly.MinValue, last ?? DateOnly.MaxValue);
    }

    private static ActivityGoalHistory ReadActivityHistory(SqliteCommand command, DateOnly first, DateOnly last,
        bool validate = false)
    {
        command.Parameters.Clear();
        command.CommandText = "SELECT value FROM settings WHERE key = 'connected_activity_goals';";
        var baseline = command.ExecuteScalar() is { } value ? DecodeGoals(value, false) : new ActivityGoals();
        var days = ReadChanges(ActivityDayPrefix, true).Select(row => new DatedActivityGoals(row.Day, row.Value)).ToArray();
        var workouts = ReadChanges(WorkoutDayPrefix, false).Select(row => new DatedWorkoutGoals(row.Day, row.Value.Weekly)).ToArray();
        var allowances = ReadChanges(AllowanceDayPrefix, false).Select(row => new DatedAllowance(row.Day, row.Value.Allowance)).ToArray();
        return new(baseline, days) { Workouts = workouts, Allowances = allowances };

        // A range needs one earlier change from each timeline. During restore,
        // validate every key, including those with invalid date suffixes.
        IEnumerable<(DateOnly Day, ActivityGoals Value)> ReadChanges(string prefix, bool daily)
        {
            command.Parameters.Clear();
            command.CommandText = validate ? "SELECT key,value FROM settings WHERE key GLOB $pattern ORDER BY key;" : """
                SELECT key,value FROM settings WHERE key BETWEEN
                    COALESCE((SELECT MAX(key) FROM settings WHERE key BETWEEN $low AND $first), $low)
                    AND $last ORDER BY key;
                """;
            if (validate) command.Parameters.AddWithValue("$pattern", prefix + "*");
            else
            {
                command.Parameters.AddWithValue("$low", prefix + DayKey(DateOnly.MinValue));
                command.Parameters.AddWithValue("$first", prefix + DayKey(first));
                command.Parameters.AddWithValue("$last", prefix + DayKey(last));
            }
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string key = reader.GetString(0);
                var start = ReadDayKey(key[prefix.Length..]);
                var entry = DecodeGoals(reader.GetValue(1), daily);
                if (key != prefix + DayKey(start) ||
                    !daily && (entry.Daily != new ActivityGoals() ||
                        (prefix == AllowanceDayPrefix ? entry.Weekly != null : entry.Allowance != null)))
                    throw new InvalidDataException("Invalid dated activity goals.");
                yield return (start, entry);
            }
        }
    }

    private static ActivityGoals DecodeGoals(object value, bool daily)
    {
        try
        {
            if (value is string json && json.Length <= 2048 && json.StartsWith('{') &&
                JsonSerializer.Deserialize(json, DiaryJsonContext.Default.ActivityGoals) is { IsValid: true } goals &&
                (!daily || goals is { Weekly: null, Allowance: null }))
                return goals;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid activity goals.", error); }
        throw new InvalidDataException("Invalid activity goals.");
    }

    internal void SaveActivityGoals(ActivityGoals goals, DateOnly? start = null, ActivityGoalHistory? expected = null)
    {
        if (!goals.IsValid) throw new ArgumentException("Check the activity goals.");
        var effective = start ?? PlanDay();
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var history = CheckActivityHistory(command, expected);
        var today = PlanDay();
        // Preserve legacy daily fields. A cleared set of targets is an explicit dated
        // row too, so a preceding goal cannot leak through an intentional gap.
        // A rule takes effect now even when weekly goals start on a different day.
        if (history.AllowanceChange(today) == null || goals.Allowance != history.On(today).Allowance)
            Write(AllowanceDayPrefix + DayKey(today), new ActivityGoals(Allowance: goals.Allowance));
        if (goals.Daily != history.On(effective).Daily)
            Write(ActivityDayPrefix + DayKey(effective), goals.Daily);
        if (goals.Weekly != history.WeeklyOn(effective))
            Write(WorkoutDayPrefix + DayKey(effective), new ActivityGoals(Weekly: goals.Weekly));
        tx.Commit();

        void Write(string key, ActivityGoals settings)
        {
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO settings(key,value) VALUES ($key,$goals)
                ON CONFLICT(key) DO UPDATE SET value=excluded.value;
                """;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$goals", JsonSerializer.Serialize(settings, DiaryJsonContext.Default.ActivityGoals));
            command.ExecuteNonQuery();
        }
    }

    internal void CancelScheduledActivityGoals(DateOnly start, ActivityGoalHistory expected)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        CheckActivityHistory(command, expected);
        if (start <= PlanDay()) throw new InvalidOperationException("Only future changes can be cancelled.");
        command.Parameters.Clear();
        command.CommandText = "DELETE FROM settings WHERE key IN ($date, $workout);";
        command.Parameters.AddWithValue("$date", ActivityDayPrefix + DayKey(start));
        command.Parameters.AddWithValue("$workout", WorkoutDayPrefix + DayKey(start));
        if (command.ExecuteNonQuery() == 0) throw new InvalidOperationException("This change is no longer scheduled.");
        tx.Commit();
    }

    private static ActivityGoalHistory CheckActivityHistory(SqliteCommand command, ActivityGoalHistory? expected)
    {
        var current = ReadActivityHistory(command, DateOnly.MinValue, DateOnly.MaxValue);
        if (expected != null && (current.Baseline != expected.Baseline || !current.Changes.SequenceEqual(expected.Changes) ||
            !current.Workouts.SequenceEqual(expected.Workouts) || !current.Allowances.SequenceEqual(expected.Allowances)))
            throw new InvalidOperationException("Goals changed. Reopen the editor to review them.");
        return current;
    }
}
