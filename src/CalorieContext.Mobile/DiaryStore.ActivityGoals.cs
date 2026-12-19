using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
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
        command.CommandText = "SELECT value FROM settings WHERE key = 'connected_activity_goals';";
        var baseline = command.ExecuteScalar() is { } value ? DecodeGoals(value, false) : new ActivityGoals();
        // Single-day tiles need only the most recent applicable row. A report also
        // needs each change in its date range. Restore checks every key, even malformed dates.
        command.CommandText = validate ? "SELECT key,value FROM settings WHERE key GLOB 'activity_goal_*' ORDER BY key;" : """
            SELECT key,value FROM settings WHERE key BETWEEN
                COALESCE((SELECT MAX(key) FROM settings WHERE key BETWEEN $low AND $first), $low)
                AND $last ORDER BY key;
            """;
        if (!validate)
        {
            command.Parameters.AddWithValue("$low", ActivityDayPrefix + DayKey(DateOnly.MinValue));
            command.Parameters.AddWithValue("$first", ActivityDayPrefix + DayKey(first));
            command.Parameters.AddWithValue("$last", ActivityDayPrefix + DayKey(last));
        }
        List<DatedActivityGoals> entries = [];
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string key = reader.GetString(0);
            var start = ReadDayKey(key[ActivityDayPrefix.Length..]);
            if (key != ActivityDayPrefix + DayKey(start) || entries.Count > 0 && start <= entries[^1].Start)
                throw new InvalidDataException("Invalid activity goal date.");
            entries.Add(new(start, DecodeGoals(reader.GetValue(1), true)));
        }
        return new(baseline, entries.ToArray());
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
        var globals = history.Baseline with { Weekly = goals.Weekly, Allowance = goals.Allowance };
        // Preserve legacy daily fields. A cleared set of targets is an explicit dated
        // row too, so a preceding goal cannot leak through an intentional gap.
        if (globals != history.Baseline) Write("connected_activity_goals", globals);
        if (goals.Daily != history.On(effective).Daily)
            Write(ActivityDayPrefix + DayKey(effective), goals.Daily);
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
        command.CommandText = "DELETE FROM settings WHERE key = $date;";
        command.Parameters.AddWithValue("$date", ActivityDayPrefix + DayKey(start));
        if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("This change is no longer scheduled.");
        tx.Commit();
    }

    private static ActivityGoalHistory CheckActivityHistory(SqliteCommand command, ActivityGoalHistory? expected)
    {
        var current = ReadActivityHistory(command, DateOnly.MinValue, DateOnly.MaxValue);
        if (expected != null && (current.Baseline != expected.Baseline || !current.Changes.SequenceEqual(expected.Changes)))
            throw new InvalidOperationException("Goals changed. Reopen the editor to review them.");
        return current;
    }
}
