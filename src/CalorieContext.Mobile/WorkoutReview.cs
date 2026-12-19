using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record WeeklyWorkoutGoals(int? Minutes, int? Sessions, double? RunningKm)
{
    internal string Description => string.Join(" · ", new[]
    {
        Minutes is int m ? $"{m:N0} min" : null,
        Sessions is int n ? n == 1 ? "1 workout" : $"{n} workouts" : null,
        RunningKm is double km ? $"{km:0.##} km running" : null
    }.OfType<string>());

    internal bool IsValid => Minutes is null or (> 0 and <= 10080) && Sessions is null or (> 0 and <= 1000)
        && RunningKm is null or (>= 0.01 and <= 7000);

    internal static bool TryRead(string? minutes, string? sessions, string? km,
        out WeeklyWorkoutGoals? goals, out string error)
    {
        static int? Whole(string? input) => string.IsNullOrWhiteSpace(input) ? null :
            int.TryParse(input.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int n) ? n : -1;
        double? distance = string.IsNullOrWhiteSpace(km) ? null :
            double.TryParse(km.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out double d) ||
            double.TryParse(km.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d) ? d : -1;
        goals = new(Whole(minutes), Whole(sessions), distance);
        error = goals.Minutes is < 1 or > 10080 ? "Enter 1 to 10,080 whole exercise minutes per week."
            : goals.Sessions is < 1 or > 1000 ? "Enter 1 to 1,000 workouts per week."
            : distance.HasValue && distance is not (>= 0.01 and <= 7000) ? "Enter a weekly running distance from 0.01 to 7,000 km."
            : "";
        if (goals is { Minutes: null, Sessions: null, RunningKm: null }) goals = null;
        return error.Length == 0;
    }

    internal IEnumerable<WorkoutGoalBar> Progress(WorkoutHistory history)
    {
        var entries = history.Entries;
        if (Minutes.HasValue) yield return new("Exercise", entries.Sum(e => e.Activity.Minutes), Minutes.Value, " min");
        if (Sessions.HasValue) yield return new("Workouts", entries.Length, Sessions.Value, "");
        if (RunningKm.HasValue)
        {
            var runs = entries.Where(e => e.Category == "Running").ToArray();
            int missing = runs.Count(r => r.Details?.Metres == null);
            yield return new("Running", runs.Sum(r => r.Details?.Metres ?? 0) / 1000, RunningKm.Value, " km", missing);
        }
    }
}

internal sealed record WorkoutGoalBar(string Name, double Amount, double Goal, string Unit, int Missing = 0)
{
    public double Fraction => Math.Clamp(Amount / Goal, 0, 1);
    public string Text => Missing > 0 && Amount == 0 ? $"— / {Goal:0.##}{Unit}" :
        $"{Amount:0.##} / {Goal:0.##}{Unit} · {Math.Floor(Amount / Goal * 100):0}%";
    public string Note => Missing == 0 ? "" : $"{Missing} {(Missing == 1 ? "run has" : "runs have")} no distance. Only known distances count.";
    public bool HasNote => Missing > 0;
}

internal sealed record WorkoutChoice(ConnectedWorkout Workout, DateOnly Day, bool Saved, bool Enrich, ActivityCheckIn[] Matches)
{
    internal bool BulkEligible => !Saved && Matches.Length == 0;
}

internal sealed record WorkoutImport(ConnectedWorkout Workout, DateOnly Day, WorkoutDetails Details);

internal static class WorkoutReview
{
    internal static DateOnly First(DateOnly end, int days, DateOnly today) =>
        today.AddDays(Math.Max(1 - HealthConnectSummary.HistoryDays, end.DayNumber - today.DayNumber + 1 - days));

    internal static HealthDay Window(DateOnly end, int days, DateOnly today, TimeZoneInfo zone) =>
        new(HealthDay.For(First(end, days, today), zone).Start, HealthDay.For(end, zone).End);

    // Use the store's 80% rule for two unsaved recordings of the same activity as well.
    internal static bool Overlap(ConnectedWorkout a, ConnectedWorkout b)
    {
        long start = Math.Max(a.Start.ToUnixTimeMilliseconds(), b.Start.ToUnixTimeMilliseconds());
        long end = Math.Min(a.End.ToUnixTimeMilliseconds(), b.End.ToUnixTimeMilliseconds());
        return a.Key == b.Key || (end - start) * 5 >= 4 * Math.Max((a.End - a.Start).TotalMilliseconds, (b.End - b.Start).TotalMilliseconds);
    }

    internal static IEnumerable<WorkoutChoice> DistinctNew(IEnumerable<WorkoutChoice> choices)
    {
        var accepted = new List<ConnectedWorkout>();
        foreach (var row in choices)
        {
            if (!row.BulkEligible || accepted.Any(w => Overlap(w, row.Workout))) continue;
            accepted.Add(row.Workout);
            yield return row;
        }
    }

    internal static WorkoutChoice[] Review(ConnectedWorkout[] sessions, DiaryStore diary, TimeZoneInfo zone)
    {
        if (sessions.Length == 0) return [];
        var saved = diary.SavedWorkouts(sessions);
        DateOnly LocalDay(ConnectedWorkout w) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(w.Start, zone).DateTime);
        var history = diary.ReadWorkoutHistory(sessions.Min(LocalDay), sessions.Max(LocalDay));
        var byDay = history.Entries.ToLookup(e => e.Activity.Day);
        return sessions.Select(w =>
        {
            var date = LocalDay(w);
            var log = new WorkoutHistory(byDay[date].ToArray());
            return new WorkoutChoice(w, date, saved.Contains(w.Key),
                log.Entries.Any(e => e.Key == w.Key && e.Start == w.Start && e.End == w.End && e.Details == null),
                log.PossibleMatches(w));
        }).ToArray();
    }
}
