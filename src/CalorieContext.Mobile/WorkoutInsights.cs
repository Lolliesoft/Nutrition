namespace CalorieContext.Mobile;

internal enum WorkoutMeasure { Minutes, Sessions, Distance, ActiveCalories }

// Only saved sessions belong here. The connected daily total can already include
// these workouts as well as activity outside them.
internal sealed record WorkoutEnergy(int Sessions, int Days, double Minutes, int Known, double? ActiveKcal, string Sources)
{
    internal bool PossibleOverlap { get; init; }
    internal string Summary => $"{ActivityCheckIn.FormatMinutes(Minutes)} · {Sessions} {(Sessions == 1 ? "session" : "sessions")} · " +
        $"{Days} active {(Days == 1 ? "day" : "days")}";
    internal string Total => Sessions == 0 ? "No saved workouts" :
        ActiveKcal is not double value ? "Active calories unavailable" :
        $"{Amount(value)} active kcal" + (Known < Sessions ? " (partial)" : "") + (PossibleOverlap ? " · Check overlap" : "");
    internal string Coverage => string.Join("\n", new[]
    {
        Known == Sessions ? null : $"Active calories available for {Known} of {Sessions} sessions. Total calories and unknown values are excluded.",
        PossibleOverlap ? "Saved sessions may overlap. Review check-ins before using these totals." : null
    }.OfType<string>());
    internal static string Amount(double value) => value is > 0 and < 1 ? "<1" : value.ToString("N0");

    internal static WorkoutEnergy Create(WorkoutEntry[] entries)
    {
        // Use the same precedence as Check-ins, including an explicit watch zero
        // and the saved diary value when the link contains no active reading.
        static string Source(WorkoutEntry entry) => entry.Details?.ActiveKcal.HasValue == true
            ? "Health Connect" : entry.Activity.Energy?.Method switch
            {
                "device-active" => "Device",
                "manual-active" => "Manual",
                _ => "Estimated"
            };
        var available = entries.Where(e => e.ActiveKcal.HasValue).ToArray();
        var sources = available.GroupBy(Source).OrderByDescending(g => g.Sum(e => e.ActiveKcal)).ThenBy(g => g.Key)
            .Select(g => $"{g.Key} · {Amount(g.Sum(e => e.ActiveKcal!.Value))} kcal");
        return new(entries.Length, entries.Select(e => e.Activity.Day).Distinct().Count(), entries.Sum(e => e.Activity.Minutes),
            available.Length, available.Length == 0 ? null : available.Sum(e => e.ActiveKcal), string.Join("\n", sources))
        { PossibleOverlap = SavedActivityDay.HasOverlap(entries) };
    }
}

internal sealed record WorkoutInsights(DateOnly First, DateOnly End, DatedReading[] Readings,
    string Total, string Comparison, string BestDuration, string BestDistance, string Coverage)
{
    internal WorkoutEnergy? Energy { get; init; }
    internal HashSet<DateOnly> PartialDays { get; init; } = [];

    internal static WorkoutInsights Create(WorkoutHistory history, DateOnly end, int days, WorkoutMeasure measure,
        string? type = null, DateOnly? today = null)
    {
        DateOnly Back(int offset) => DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - offset));
        var first = Back(days - 1);
        var all = history.Entries.Where(e => e.Activity.Day <= end && (type == null || e.Category == type)).ToArray();
        var period = all.Where(e => e.Activity.Day >= first).ToArray();
        bool calories = measure == WorkoutMeasure.ActiveCalories;
        var energy = calories ? WorkoutEnergy.Create(period) : null;
        static double Km(WorkoutEntry e) => e.Details?.Metres / 1000 ?? 0;
        double Value(WorkoutEntry[] entries) => measure switch
        {
            WorkoutMeasure.Minutes => entries.Sum(e => e.Activity.Minutes),
            WorkoutMeasure.Distance => entries.Sum(Km),
            WorkoutMeasure.ActiveCalories => entries.Sum(e => e.ActiveKcal ?? 0),
            _ => entries.Length
        };
        string Amount(double value) => measure switch
        {
            WorkoutMeasure.Minutes => $"{value:0.##} min",
            WorkoutMeasure.Distance => $"{value:0.##} km",
            _ => value == 1 ? "1 session" : $"{value:0} sessions"
        };
        int Missing(WorkoutEntry[] entries) => measure switch
        {
            WorkoutMeasure.Distance => entries.Count(e => e.Details?.Metres == null),
            WorkoutMeasure.ActiveCalories => entries.Count(e => e.ActiveKcal == null),
            _ => 0
        };
        bool Known(WorkoutEntry[] entries) => entries.Length == 0 ? !calories : Missing(entries) < entries.Length;
        string Describe(WorkoutEntry[] entries) => calories ? WorkoutEnergy.Create(entries).Total :
            !Known(entries) ? "No distance data" :
            Amount(Value(entries)) + (Missing(entries) == 0 ? "" : " (partial)");
        var readings = new List<DatedReading>();
        var partialDays = new HashSet<DateOnly>();
        var byDay = period.ToLookup(e => e.Activity.Day);
        for (int i = first.DayNumber; i <= end.DayNumber; i++)
        {
            var day = DateOnly.FromDayNumber(i);
            var entries = byDay[day].ToArray();
            if (!Known(entries) || (day > today && entries.Length == 0)) continue;
            readings.Add(new(day, Value(entries)));
            if (Missing(entries) > 0) partialDays.Add(day);
        }

        var current = period.Where(e => e.Activity.Day >= Back(6)).ToArray();
        var previous = all.Where(e => e.Activity.Day >= Back(13) && e.Activity.Day < Back(6)).ToArray();
        string comparison = $"{Back(6):MMM d} – {end:MMM d}   ·   {Describe(current)}";
        if (end.DayNumber >= 13)
        {
            comparison += $"\n{Back(13):MMM d} – {Back(7):MMM d}   ·   {Describe(previous)}";
            if (end > today) comparison += "\nSelected week still in progress";
            else if (Known(current) && Missing(current) + Missing(previous) == 0 && Value(previous) > 0 &&
                !(calories && (SavedActivityDay.HasOverlap(current) || SavedActivityDay.HasOverlap(previous))))
            {
                double change = Math.Round((Value(current) / Value(previous) - 1) * 100, 1);
                comparison += change == 0 ? "\nUnchanged from the previous week" :
                    $"\n{Math.Abs(change):0.#}% {(change > 0 ? "more" : "less")} than the previous week";
            }
        }
        var longest = all.MaxBy(e => e.Activity.Minutes);
        var farthest = all.Where(e => Km(e) > 0).MaxBy(Km);
        string Record(WorkoutEntry e) => $"{e.Name} · {e.Activity.Day:MMM d, yyyy}";
        return new(first, end, readings.ToArray(), energy?.Total ?? Describe(period), comparison,
            longest == null ? "No saved workouts yet." : $"Longest session · {longest.Duration}\n{Record(longest)}",
            farthest == null ? "" : $"Farthest session · {Km(farthest):0.##} km\n{Record(farthest)}",
            energy != null ? energy.Coverage :
            Missing(period) > 0 ? $"{Missing(period)} of {period.Length} sessions have no distance. Only known distances are included." :
                "Days without saved workouts count as zero.")
        { Energy = energy, PartialDays = partialDays };
    }
}
