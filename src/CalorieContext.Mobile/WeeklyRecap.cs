namespace CalorieContext.Mobile;

internal sealed record WeeklyRecap(string Headline, string[] Highlights)
{
    internal string[] SummaryLines { get; init; } = [];

    internal static WeeklyRecap Create(DiaryWeek week, int? previousLogged, WorkoutWeek? workouts)
    {
        string headline = week.LoggedDays switch
        {
            7 => "Food logged all seven days",
            0 => "No food logged this week",
            1 => "Food logged on one day",
            _ => $"Food logged on {week.LoggedDays} of 7 days"
        };
        List<string> lines = [];
        if (previousLogged is int prior && prior != week.LoggedDays)
        {
            int change = Math.Abs(week.LoggedDays - prior);
            lines.Add($"{change} {(week.LoggedDays > prior ? "more" : "fewer")} {(change == 1 ? "day" : "days")} logged than last week");
        }
        List<string> nutrition = [];
        foreach (var row in GoalRow.Create(week, null).Where(r => (r.Name is "Protein" or "Water") && r.Compared > 0))
            nutrition.Add($"{row.Name} goal met on {row.Reached} of {row.Compared} {(row.Compared == 1 ? "day" : "days")}");
        if (week.Water.Count > 0 && !week.Days.Any(d => d.Plan.Water > 0))
            nutrition.Add($"Water · {week.Unit.Format(week.Water.Sum(d => d.Millilitres))} logged");
        if (workouts != null && (workouts.Sessions > 0 || workouts.Goals != null))
        {
            lines.Add(workouts.Compared > 0
                ? $"Workouts · {workouts.Met} of {workouts.Compared} goals met · {workouts.Sessions} saved {(workouts.Sessions == 1 ? "session" : "sessions")}"
                : $"Workouts · {workouts.Totals}");
            if (workouts.UnknownGoal) lines.Add("Some runs lack distance. The running goal is still unresolved.");
        }
        if (lines.Count == 0 && nutrition.Count == 0)
            lines.Add(week.LoggedDays == 0 ? "This recap fills in as you log meals, water or workouts." :
                "Set protein or water goals in Profile to track them here.");
        return new(headline, [..lines, ..nutrition]) { SummaryLines = lines.ToArray() };
    }

    internal static string Connected(ActivityWeek week) => string.Join("\n",
        week.Series.Where(s => s.Metric is HealthMeasure.Steps or HealthMeasure.Sleep)
            .Select(s => (s.Metric, Text: s.GoalSummary(week.Goals)))
            .Where(s => s.Text.Length > 0)
            .Select(s => $"{(s.Metric == HealthMeasure.Steps ? "Steps" : "Sleep")} · {s.Text}"));
}

// The reminder is delivered in local time and reviews the previous seven complete days.
internal readonly record struct RecapSchedule(DayOfWeek Day, TimeOnly Time)
{
    internal static RecapSchedule FromSettings(int day, int minute) =>
        new(day is >= 0 and <= 6 ? (DayOfWeek)day : DayOfWeek.Monday,
            minute is >= 0 and < 1440 ? TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)) : new(9, 0));

    internal (DateTime Next, bool Due) Check(DateTime localNow, int lastSentDay, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(localNow);
        int ahead = ((int)Day - (int)today.DayOfWeek + 7) % 7;
        bool passed = ahead == 0 && TimeOnly.FromDateTime(localNow) >= Time;
        bool due = passed && lastSentDay != today.DayNumber;
        if (passed || ahead == 0 && lastSentDay == today.DayNumber) ahead = 7;
        var next = today.AddDays(ahead).ToDateTime(Time);
        while (zone.IsInvalidTime(next)) next = next.AddMinutes(1);
        return (next, due);
    }
}
