namespace CalorieContext.Mobile;

internal enum WorkoutMeasure { Minutes, Sessions, Distance }

internal sealed record WorkoutInsights(DateOnly First, DateOnly End, DatedReading[] Readings,
    string Total, string Comparison, string BestDuration, string BestDistance, string Coverage)
{
    internal static WorkoutInsights Create(WorkoutHistory history, DateOnly end, int days, WorkoutMeasure measure,
        string? type = null)
    {
        DateOnly Back(int offset) => DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - offset));
        var first = Back(days - 1);
        var all = history.Entries.Where(e => e.Activity.Day <= end && (type == null || e.Category == type)).ToArray();
        var period = all.Where(e => e.Activity.Day >= first).ToArray();
        static double Km(WorkoutEntry e) => e.Details?.Metres / 1000 ?? 0;
        double Value(WorkoutEntry[] entries) => measure switch
        {
            WorkoutMeasure.Minutes => entries.Sum(e => e.Activity.Minutes),
            WorkoutMeasure.Distance => entries.Sum(Km),
            _ => entries.Length
        };
        string Amount(double value) => measure switch
        {
            WorkoutMeasure.Minutes => $"{value:0.##} min",
            WorkoutMeasure.Distance => $"{value:0.##} km",
            _ => value == 1 ? "1 session" : $"{value:0} sessions"
        };
        int Missing(WorkoutEntry[] entries) => measure == WorkoutMeasure.Distance ?
            entries.Count(e => e.Details?.Metres == null) : 0;
        bool Known(WorkoutEntry[] entries) => entries.Length == 0 || Missing(entries) < entries.Length;
        string Describe(WorkoutEntry[] entries) => !Known(entries) ? "No distance data" :
            Amount(Value(entries)) + (Missing(entries) == 0 ? "" : " (partial)");
        var readings = new List<DatedReading>();
        var byDay = period.ToLookup(e => e.Activity.Day);
        for (int i = first.DayNumber; i <= end.DayNumber; i++)
        {
            var day = DateOnly.FromDayNumber(i);
            var entries = byDay[day].ToArray();
            if (Known(entries)) readings.Add(new(day, Value(entries)));
        }

        var current = period.Where(e => e.Activity.Day >= Back(6)).ToArray();
        var previous = all.Where(e => e.Activity.Day >= Back(13) && e.Activity.Day < Back(6)).ToArray();
        string comparison = $"{Back(6):MMM d} – {end:MMM d}   ·   {Describe(current)}";
        if (end.DayNumber >= 13)
        {
            comparison += $"\n{Back(13):MMM d} – {Back(7):MMM d}   ·   {Describe(previous)}";
            if (Missing(current) + Missing(previous) == 0 && Value(previous) > 0)
            {
                double change = Math.Round((Value(current) / Value(previous) - 1) * 100, 1);
                comparison += change == 0 ? "\nUnchanged from the previous week" :
                    $"\n{Math.Abs(change):0.#}% {(change > 0 ? "more" : "less")} than the previous week";
            }
        }
        var longest = all.MaxBy(e => e.Activity.Minutes);
        var farthest = all.Where(e => Km(e) > 0).MaxBy(Km);
        string Record(WorkoutEntry e) => $"{e.Name} · {e.Activity.Day:MMM d, yyyy}";
        return new(first, end, readings.ToArray(), Describe(period), comparison,
            longest == null ? "No saved workouts yet." : $"Longest session · {longest.Duration}\n{Record(longest)}",
            farthest == null ? "" : $"Farthest session · {Km(farthest):0.##} km\n{Record(farthest)}",
            Missing(period) > 0 ? $"{Missing(period)} of {period.Length} sessions have no distance. Only known distances are included." :
                "Days without saved workouts count as zero.");
    }
}
