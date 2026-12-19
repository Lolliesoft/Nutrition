using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal readonly record struct WorkoutSample(DateOnly Day, double Minutes, bool Running, double? Metres);

// Week boundaries follow the date chosen in Workouts, including for prior bests.
// Only saved activities count. A live watch summary must never add a second workout.
internal sealed record WorkoutWeek(DateOnly End, int Days, int Sessions, double Minutes, double Kilometres,
    int UnknownRuns, WeeklyWorkoutGoals? Goals)
{
    public string Dates => $"{End.AddDays(-6):MMM d} – {End:MMM d}";
    public string Totals => $"{Minutes:0.##} min · {Sessions} {(Sessions == 1 ? "session" : "sessions")} · {Days} active {(Days == 1 ? "day" : "days")}";
    public string TargetText => Goals?.Description ?? "No goals";
    public string GoalResult => Compared == 0 ? "—" : $"{Met} / {Compared}";
    public double Fraction => Compared == 0 ? 0 : Met / (double)Compared;
    internal int Met => (Minutes >= Goals?.Minutes ? 1 : 0) + (Sessions >= Goals?.Sessions ? 1 : 0)
        + (Kilometres >= Goals?.RunningKm ? 1 : 0);
    internal bool UnknownGoal => UnknownRuns > 0 && Kilometres < Goals?.RunningKm;
    internal int Compared => (Goals?.Minutes != null ? 1 : 0) + (Goals?.Sessions != null ? 1 : 0)
        + (Goals?.RunningKm != null && !UnknownGoal ? 1 : 0);
    public string Detail => (UnknownRuns > 0 && Kilometres == 0 ? "Running · distance incomplete" :
        $"Running · {Kilometres:0.##} km" + (UnknownRuns > 0 ? " recorded (partial)" : ""))
        + (UnknownGoal ? "\nDistance goal unresolved" : "") + "\nGoals · " + TargetText;
}

internal sealed record WorkoutPerformance(WorkoutWeek[] Weeks, string[] Bests)
{
    internal WorkoutWeek Current => Weeks[0];
    internal string Consistency
    {
        get
        {
            int active = Weeks.Count(w => w.Sessions > 0);
            int goals = Weeks.Sum(w => w.Compared);
            return $"Active in {active} of {Weeks.Length} {(Weeks.Length == 1 ? "week" : "weeks")}" +
                (goals > 0 ? $" · {Weeks.Sum(w => w.Met)} of {goals} weekly goals met" : "");
        }
    }
    internal string Comparison
    {
        get
        {
            if (Weeks.Length < 2) return "No previous week available.";
            var p = Weeks[1];
            static string Delta(double n) => n.ToString("+0.##;−0.##;0");
            var distance = Current.UnknownRuns + p.UnknownRuns > 0 ? "running distance incomplete" :
                $"{Delta(Current.Kilometres - p.Kilometres)} km running";
            int change = Current.Sessions - p.Sessions;
            return $"Since last week · {Delta(Current.Minutes - p.Minutes)} min · {Delta(change)} {(Math.Abs(change) == 1 ? "workout" : "workouts")} · {distance}";
        }
    }

    internal static WorkoutPerformance Create(DateOnly end, IEnumerable<WorkoutSample> data, ActivityGoalHistory history)
    {
        end = DiaryWeek.ClampEnd(end);
        var periods = data.Where(s => s.Day <= end)
            .GroupBy(s => (end.DayNumber - s.Day.DayNumber) / 7).ToDictionary(g => g.Key);
        int count = (end.DayNumber + 1) / 7;
        WorkoutWeek Week(int offset)
        {
            var finish = end.AddDays(-7 * offset);
            IEnumerable<WorkoutSample> items = periods.TryGetValue(offset, out var group) ? group : [];
            var runs = items.Where(s => s.Running).ToArray();
            return new(finish, items.Select(s => s.Day).Distinct().Count(), items.Count(), items.Sum(s => s.Minutes),
                runs.Sum(s => s.Metres ?? 0) / 1000, runs.Count(s => !s.Metres.HasValue), history.WeeklyOn(finish));
        }
        var weeks = Enumerable.Range(0, Math.Min(4, count)).Select(Week).ToArray();
        var saved = periods.Keys.Where(i => i < count).Order().Select(Week).ToArray();
        List<string> records = [];
        void Best(string label, Func<WorkoutWeek, double> value, string unit)
        {
            var best = saved.MaxBy(value);
            if (best == null || value(best) <= 0) return;
            records.Add($"{label} · {value(best):0.##}{unit}\nWeek ending {best.End:MMM d, yyyy}");
        }
        Best("Exercise", w => w.Minutes, " min");
        Best("Workouts", w => w.Sessions, "");
        Best("Recorded running", w => w.UnknownRuns == 0 ? w.Kilometres : 0, " km");
        return new(weeks, records.ToArray());
    }
}

internal sealed partial class DiaryStore
{
    internal WorkoutPerformance ReadWorkoutPerformance(DateOnly end)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadWorkoutPerformance(db, transaction, DiaryWeek.ClampEnd(end));
    }

    private static WorkoutPerformance ReadWorkoutPerformance(SqliteConnection db, SqliteTransaction tx, DateOnly end)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var goals = ReadActivityHistory(command, DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - 21)), end);
        command.Parameters.Clear();
        command.CommandText = """
            SELECT a.day, a.minutes, COALESCE(d.kind, a.name), d.metres
            FROM activity_checkins a LEFT JOIN workout_details d ON d.activity_id = a.id
            WHERE a.day <= $end;
            """;
        command.Parameters.AddWithValue("$end", DayKey(end));
        using var rows = command.ExecuteReader();
        IEnumerable<WorkoutSample> Samples()
        {
            while (rows.Read())
                yield return new(ReadDayKey(rows.GetString(0)), rows.GetDouble(1),
                    WorkoutHistory.Category(rows.GetString(2)) == "Running", rows.IsDBNull(3) ? null : rows.GetDouble(3));
        }
        return WorkoutPerformance.Create(end, Samples(), goals);
    }
}
