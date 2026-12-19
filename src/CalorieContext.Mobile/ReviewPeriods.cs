namespace CalorieContext.Mobile;

// Zero preserves rolling reports for earlier backups.
internal enum ReviewWeek { Rolling, Monday, Sunday }

internal readonly record struct ReviewPeriod(DateOnly First, DateOnly Last)
{
    internal int Count => Last.DayNumber - First.DayNumber + 1;
    internal string Label => First.ToString(First.Year == Last.Year ? "MMM d" : "MMM d, yyyy") + $" – {Last:MMM d, yyyy}";
    internal static readonly string[] Choices = ["Rolling 7 days", "Monday to Sunday", "Sunday to Saturday"];

    internal static ReviewPeriod Week(DateOnly selected, ReviewWeek mode)
    {
        int offset = mode switch
        {
            ReviewWeek.Monday => ((int)selected.DayOfWeek + 6) % 7,
            ReviewWeek.Sunday => (int)selected.DayOfWeek,
            _ => 6
        };
        var end = DateOnly.FromDayNumber(Math.Clamp(selected.DayNumber + 6 - offset, 6, DateOnly.MaxValue.DayNumber));
        return new(end.AddDays(-6), end);
    }

    internal static ReviewPeriod Completed(DateOnly selected, ReviewWeek mode, DateOnly today)
    {
        var week = Week(selected < today ? selected : today.AddDays(-1), mode);
        return week.Last < today ? week : Week(week.First.AddDays(-1), mode);
    }

    internal static ReviewPeriod Month(DateOnly selected, DateOnly today)
    {
        if (selected > today) selected = today;
        var first = new DateOnly(selected.Year, selected.Month, 1);
        var last = first.AddDays(DateTime.DaysInMonth(first.Year, first.Month) - 1);
        return new(first, last < today ? last : today);
    }

    internal static ReviewPeriod Upcoming(DateOnly today, ReviewWeek mode)
    {
        var start = Week(today, mode).Last.AddDays(1);
        return new(start, start.AddDays(6));
    }

    internal bool CanRead(DateOnly today) => First <= today && Last.DayNumber > today.DayNumber - HealthConnectSummary.HistoryDays;
}

[Flags]
internal enum RecapSections { Nutrition = 1, Water = 2, Workouts = 4, Connected = 8, Weight = 16, Health = 32, Targets = 64, All = 127 }

internal sealed record RecapStat(string Name, string Value, string Coverage, string Goal, GoalCell[] Days, RecapSections Section)
{
    internal string Detail => Goal.Length > 0 ? $"{Coverage} · {Goal}" : Coverage;
    internal bool HasReadings => Days.Any(c => c.Amount.HasValue);

    internal string ChangeFrom(RecapStat previous)
    {
        double? Aggregate(RecapStat stat) => stat.Section == RecapSections.Workouts
            ? stat.Days.Sum(c => c.Amount ?? 0) : stat.Days.Average(c => c.Amount);
        if (Name != previous.Name || Aggregate(previous) is not double a || Aggregate(this) is not double b) return "";
        if (a == 0) return b == 0 ? "No change" : "";
        double percent = Math.Round((b - a) / a * 100, 1, MidpointRounding.AwayFromZero);
        return percent == 0 ? "No change" : percent.ToString("+0.#;−0.#;0") + "%";
    }
}

// The same per-day cells drive the diary links, counts, comparisons and export.
// An absent value never enters the denominator, but a measured zero does.
internal sealed record RecapData(IReadOnlyList<TrendDay> Days, IReadOnlyList<WaterDayTotal> Water,
    IReadOnlyList<ActivityDayTotal> Workouts, WaterUnit Unit)
{
    internal ReviewPeriod Period => new(Days[0].Date, Days[^1].Date);
    internal int Logged => Days.Count(d => d.HasEntries);
    internal string FoodSummary => $"{Logged} of {Days.Count} days with food logged";

    internal RecapStat[] Stats(ActivityWeek? activity = null, RecapSections sections = RecapSections.All)
    {
        var list = new List<RecapStat>();
        var rows = GoalRow.Create(Days, Water, Unit, activity);
        foreach (var row in rows)
        {
            var metric = row.Metric;
            var section = metric.HasValue ? RecapSections.Connected :
                row.Name == "Water" ? RecapSections.Water : RecapSections.Nutrition;
            if (!sections.HasFlag(section)) continue;
            var available = row.Cells.Where(c => c.Amount.HasValue).ToArray();
            string value = "—";
            if (available.Length > 0)
            {
                var mean = available.Average(c => c.Amount!.Value);
                value = row.Name switch
                {
                    "Calories" => Nutrition.FormatCalories(mean),
                    "Water" => Unit.Format((long)Math.Round(mean, MidpointRounding.AwayFromZero)),
                    _ when metric.HasValue => ActivityGoals.Format(metric.Value, mean),
                    _ => Nutrition.FormatGrams(mean)
                };
            }
            string goal = row.Compared == 0 ? "" : row.Name switch
            {
                "Calories" => $"{row.Cells.Count(c => c.Mark is GoalMark.Below or GoalMark.At)}/{row.Compared} at or below target",
                _ => $"{row.Reached}/{row.Compared} at or above target"
            };
            list.Add(new(row.Name, value, $"{available.Length}/{Days.Count} days", goal, row.Cells, section));
        }
        if (sections.HasFlag(RecapSections.Workouts))
        {
            var daily = Workouts.ToDictionary(w => w.Day);
            var cells = Days.Select(d => daily.TryGetValue(d.Date, out var w)
                ? new GoalCell(d.Date, w.Minutes, null, $"{Sessions(w.Sessions)} · {w.Minutes:0.##} min")
                : new GoalCell(d.Date, null, null, "No saved workout")).ToArray();
            list.Add(new("Workouts", $"{Workouts.Sum(w => w.Minutes):0.##} min", $"{Workouts.Count}/{Days.Count} active days",
                Sessions(Workouts.Sum(w => w.Sessions)), cells, RecapSections.Workouts));
        }
        return list.ToArray();

        static string Sessions(int count) => count == 1 ? "1 session" : $"{count} sessions";
    }

    // Include partial calendar weeks only for the dates that belong to the selected month.
    internal IGrouping<int, TrendDay>[] Weeks(ReviewWeek mode) => Days.GroupBy(day => mode == ReviewWeek.Rolling
        ? (day.Date.DayNumber - Period.First.DayNumber) / 7 : ReviewPeriod.Week(day.Date, mode).First.DayNumber).ToArray();

    internal string Consistency(ReviewWeek mode)
    {
        var blocks = Weeks(mode);
        var active = Workouts.Select(w => w.Day).ToHashSet();
        return $"Workouts in {blocks.Count(block => block.Any(d => active.Contains(d.Date)))} of {blocks.Length} " +
            (mode == ReviewWeek.Rolling ? "seven-day blocks" : "calendar weeks") + " · partial weeks included";
    }
}

internal sealed partial class DiaryStore
{
    internal RecapData ReadRecap(ReviewPeriod period)
    {
        if (period.Count is < 1 or > 31) throw new ArgumentOutOfRangeException(nameof(period));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var (first, end) = period;
        var byDay = ReadDiaryRange(db, tx, first, end).ToLookup(f => f.Day);
        var plans = PlansFor(db, tx, first, end);
        var days = Enumerable.Range(0, period.Count).Select(first.AddDays)
            .Select(day => TrendDay.Create(day, byDay[day]) with { Plan = plans(day) }).ToArray();
        return new(days, ReadWeekWater(db, tx, first, end), ReadWeekCheckIns(db, tx, first, end).ActivityDays,
            ReadWaterUnit(db, tx));
    }

    internal WeeklyReport ReadRecapWeek(DateOnly selected, bool completed = false)
    {
        var mode = ReadOverviewSettings().Week;
        // A reminder carries yesterday's date. Opening it late must still show the week it referred to.
        var today = PlanDay();
        var range = completed ? ReviewPeriod.Completed(selected, mode, selected < today ? selected.AddDays(1) : today)
            : ReviewPeriod.Week(selected, mode);
        return ReadWeeklyReport(range.Last);
    }
}
