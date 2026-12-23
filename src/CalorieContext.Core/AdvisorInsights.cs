namespace CalorieContext.Core;

// Dates are the unit of comparison, including for checks that run once per meal.
public sealed record CheckDate(DateOnly Day, ReviewReading[] Readings)
{
    public bool Logged => Readings.Length > 0;
    public bool Complete => Logged && Readings.All(r => r.Balance.Complete);
    public bool Outside => Readings.Any(r => r.Over || r.Balance.Met == false);
    public string Mark => !Logged ? "–" : Outside ? "!" : Complete ? "✓" : "?";
    public string Status => !Logged ? "No food logged" : Outside
        ? (Readings[0].Balance.Target!.Maximum ? "Over limit" : "Below goal") + (Complete ? "" : " · incomplete")
        : !Complete ? "Incomplete" : Readings[0].Balance.Target!.Maximum ? "Within limit" : "Goal met";
    public string Caption => $"{Day:ddd, MMM d} · {Status}";
}

public sealed record DateRate(int Complete, int Outside)
{
    public static DateRate Count(IEnumerable<CheckDate> days)
    {
        int complete = 0, outside = 0;
        foreach (var day in days.Where(d => d.Complete))
        {
            complete++;
            if (day.Outside) outside++;
        }
        return new(complete, outside);
    }

    public string Ratio => $"{Outside}/{Complete}";
    public double? Percent => Complete == 0 ? null : 100d * Outside / Complete;
}

public sealed record FoodContrast(string Name, DateRate With, DateRate Other, DateOnly[] Dates)
{
    public string Summary => $"With this food {With.Ratio} · Other days {Other.Ratio}";
}

public sealed record RecurringShare(string Meal, double Share, int Days, int Total)
{
    public string Summary => $"{Meal} provided {Share:0.#%} across those dates and appeared on {Days} of {Total}.";
}

public sealed class CheckPattern
{
    public ReviewRule Rule { get; }
    public CheckDate[] Dates { get; }
    public DateRate Current { get; }
    public DateRate Previous { get; }
    public int Incomplete { get; }
    public int PartialOver { get; }
    public string Condition => Rule.Target.Maximum ? "over limit" : "below goal";
    public string Summary => Current.Complete > 0 ? $"{Current.Ratio} complete days {Condition}" :
        Incomplete > 0 ? "No complete days" : "No food logged";
    public string? Coverage => Incomplete == 0 ? null : $"{Incomplete} incomplete" +
        (PartialOver == 0 ? "" : $" · {PartialOver} already over limit");
    public string Comparison { get; }
    public string? WeekSplit { get; }
    public RecurringShare? Meal { get; }
    public FoodContrast[] Foods { get; }
    public string? Gap { get; }
    public string Scale => Rule.PerMeal
        ? "One date counts once if any meal is over. All logged meals need data for a complete date."
        : "A complete day has this value for every logged portion.";

    internal CheckPattern(ReviewRule rule, CheckDate[] dates, IEnumerable<CheckDate> previous)
    {
        Rule = rule;
        Dates = dates;
        Current = DateRate.Count(dates);
        Previous = DateRate.Count(previous);
        Incomplete = dates.Count(d => d.Logged && !d.Complete);
        PartialOver = dates.Count(d => d.Outside && !d.Complete);
        Comparison = "A comparison needs two complete days in each period.";
        if (Previous.Complete >= 2 && Current.Complete >= 2)
        {
            double delta = Math.Round(Current.Percent!.Value - Previous.Percent!.Value, 1);
            Comparison = $"Previous {dates.Length} days · {Previous.Ratio} {Condition}. " +
                (delta == 0 ? "Same rate." : $"{Math.Abs(delta):0.#} percentage points {(delta > 0 ? "higher" : "lower")} now.");
        }
        var known = dates.Where(d => d.Complete).ToArray();
        var weekends = DateRate.Count(known.Where(d => d.Day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday));
        var weekdays = new DateRate(Current.Complete - weekends.Complete, Current.Outside - weekends.Outside);
        if (weekdays.Complete >= 2 && weekends.Complete >= 2)
            WeekSplit = $"Weekdays {weekdays.Ratio} · Weekends {weekends.Ratio} {Condition}";

        var missed = known.Where(d => d.Outside).SelectMany(d => d.Readings.Where(r => r.Balance.Met == false)).ToArray();
        if (missed.Length > 0)
        {
            var sample = missed[0].Balance;
            Gap = $"On average {sample.Amount(missed.Average(r => r.Balance.Gap!.Value))} {Condition} " +
                $"across {missed.Length} {(rule.PerMeal ? "meal" : "day")}{(missed.Length == 1 ? "" : "s")} outside the target.";
            // For daily ceilings compare repeated meal contributions, not foods missing from minimum goals.
            if (!rule.PerMeal && rule.Target.Maximum && missed.Length > 1)
            {
                var top = missed.SelectMany(r => r.Foods.Select(f => (r.Day, f.Food.Meal, Value: f.Value(rule)!.Value)))
                    .Where(f => f.Value > 0).GroupBy(f => f.Meal, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Select(f => f.Day).Distinct().Count() >= 2)
                    .OrderByDescending(g => g.Sum(f => f.Value)).FirstOrDefault();
                if (top != null)
                    Meal = new(top.Key, top.Sum(f => f.Value) / missed.Sum(r => r.Balance.Known),
                        top.Select(f => f.Day).Distinct().Count(), missed.Length);
            }
        }
        // Rank recurring foods by frequency alone. A repeated portion never counts as a second day.
        Foods = known.SelectMany(day => day.Readings.SelectMany(r => r.Foods).Select(p => p.Food.Name.Trim())
                .Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Select(name => (name, day)))
            .GroupBy(x => x.name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 2 && known.Length - g.Count() >= 2)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var with = DateRate.Count(group.Select(item => item.day));
                return new FoodContrast(group.Key, with, new(Current.Complete - with.Complete, Current.Outside - with.Outside),
                    group.Select(item => item.day.Day).ToArray());
            }).ToArray();
    }
}

public sealed record MissingPortion(DateOnly Date, string Meal, long Id, ReviewRule[] Rules);
public sealed record CheckGap(string Name, MissingPortion[] Portions)
{
    public int Days => Portions.Select(p => p.Date).Distinct().Count();
    public string Fields => string.Join(", ", Portions.SelectMany(p => p.Rules).Select(r => r.Field.Name).Distinct());
    public string Summary => $"{Portions.Length} portion{(Portions.Length == 1 ? "" : "s")} · {Days} day{(Days == 1 ? "" : "s")}";
}

public sealed record PlannedCheck(ReviewRule Rule, ReviewReading? Before, ReviewReading After)
{
    public string Title => Rule.Title + (After.Meal == null ? "" : $" · {After.Meal}");
    public bool NewlyOver => After.Over && Before?.Over != true;
    public bool ReachesGoal => !Rule.Target.Maximum && After.Balance.Met == true && (Before == null || Before.Balance.Met == false);
    public string Change => NewlyOver ? "Plan takes total over limit" :
        After.Over ? "Already over before plan" : !After.Balance.Complete ? "Incomplete projection" :
        ReachesGoal ? "Plan reaches goal" : After.Balance.Status;
    public string Amounts => $"Logged {Before?.Balance.Reading ?? "—"} → Projected {After.Balance.Reading}";
}

public sealed record OutlookDate(DateOnly Day, int Planned, PlannedCheck[] Checks)
{
    public int NewLimits => Checks.Count(c => c.NewlyOver);
    public int Incomplete => Checks.Count(c => !c.After.Balance.Complete);
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            void Add(int count, string label) { if (count > 0) parts.Add($"{count} {label}"); }
            Add(NewLimits, "newly over");
            Add(Checks.Count(c => c.After.Over && !c.NewlyOver), "already over");
            Add(Checks.Count(c => c.ReachesGoal), "newly at goal");
            Add(Incomplete, "incomplete");
            return parts.Count > 0 ? string.Join(" · ", parts) : Checks.Length == 0 ? "No numeric checks" : "View projected totals";
        }
    }
}

public sealed class AdvisorInsights
{
    public DateOnly End { get; }
    public DateOnly Start { get; }
    public int Length { get; }
    public CheckPattern[] Patterns { get; }
    public MealRoutine? Routine { get; }
    public CheckGap[] Gaps { get; }
    public OutlookDate[] Outlook { get; }
    public int LoggedDays { get; }
    public string Period => $"{Start:MMM d, yyyy} – {End:MMM d, yyyy}";
    public string PlanPeriod => $"{End:MMM d, yyyy} – {Through(End):MMM d, yyyy}";
    public string Coverage => $"{LoggedDays}/{End.DayNumber - Start.DayNumber + 1} days logged · {Patterns.Length} check{(Patterns.Length == 1 ? "" : "s")}";
    public const string Footnote = "Current settings apply to both periods. Counts use complete logged days only. Plans are separate.";
    public const string Meaning = "These patterns describe your diary. They don’t explain what caused a difference.";

    public static DateOnly Through(DateOnly end) => end.AddDays(Math.Min(6, DateOnly.MaxValue.DayNumber - end.DayNumber));
    public static DateOnly Earliest(DateOnly end, int length) => length is 7 or 30
        ? end.AddDays(-Math.Min(2 * length - 1, end.DayNumber)) : throw new ArgumentOutOfRangeException(nameof(length));

    public AdvisorInsights(DateOnly end, int length, PersonalGoal[] goals, PersonalGoal[] advisor, double? mealCarbs,
        Dictionary<DateOnly, RecordedPortion[]> history, Dictionary<DateOnly, RecordedPortion[]> plans)
    {
        var first = Earliest(end, length);
        End = end;
        Length = length;
        Start = end.AddDays(-Math.Min(length - 1, end.DayNumber));
        var rules = ReviewRule.Combine(goals, advisor, mealCarbs);
        var logged = history.Where(p => p.Key >= first && p.Key <= Through(end) && p.Value.Length > 0)
            .ToDictionary(p => p.Key, p => p.Value.Select(f => new ReviewPortion(f, false)).ToArray());
        var current = logged.Where(p => p.Key >= Start && p.Key <= end).ToArray();
        LoggedDays = current.Length;
        Routine = MealRoutine.Find(current);
        CheckPattern Pattern(ReviewRule rule)
        {
            CheckDate Measure(DateOnly date) => new(date,
                ReviewReading.Measure(rule, date, logged.GetValueOrDefault(date) ?? []).ToArray());
            return new(rule, Enumerable.Range(Start.DayNumber, end.DayNumber - Start.DayNumber + 1)
                .Select(i => Measure(DateOnly.FromDayNumber(i))).ToArray(),
                logged.Keys.Where(d => d < Start).Select(Measure));
        }
        Patterns = rules.Select(Pattern).OrderByDescending(p => p.Rule.Difference != null)
            .ThenByDescending(p => p.Current.Outside + p.PartialOver).ThenByDescending(p => p.Incomplete)
            .ThenBy(p => p.Rule.Target.Field).ToArray();
        var fields = rules.DistinctBy(r => r.Target.Field).ToArray();
        Gaps = current.SelectMany(pair => pair.Value.Select(p => (pair.Key, p, Missing: fields.Where(r => p.Value(r) == null).ToArray())))
            .Where(x => x.Missing.Length > 0).GroupBy(x => x.p.Food.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new CheckGap(g.Key, g.OrderByDescending(x => x.Key)
                .Select(x => new MissingPortion(x.Key, x.p.Food.Meal, x.p.Food.Id, x.Missing)).ToArray()))
            .OrderByDescending(g => g.Days).ThenByDescending(g => g.Portions.Length).ThenBy(g => g.Name).ToArray();
        Outlook = plans.Where(p => p.Key >= end && p.Key <= Through(end) && p.Value.Length > 0).OrderBy(p => p.Key)
            .Select(pair =>
            {
                var before = logged.GetValueOrDefault(pair.Key) ?? [];
                ReviewPortion[] after = [.. before, .. pair.Value.Select(f => new ReviewPortion(f, true))];
                var checks = rules.SelectMany(rule =>
                {
                    var consumed = ReviewReading.Measure(rule, pair.Key, before).ToArray();
                    return ReviewReading.Measure(rule, pair.Key, after).Where(r => r.Foods.Any(p => p.Planned))
                        .Select(r => new PlannedCheck(rule, consumed.FirstOrDefault(b => b.Meal == r.Meal), r));
                }).OrderByDescending(c => c.NewlyOver).ThenBy(c => c.After.Priority).ToArray();
                return new OutlookDate(pair.Key, pair.Value.Length, checks);
            }).ToArray();
    }

    // Explicit allowlist. No food names, notes, profile, food flags, diagnoses or individual dates of entries.
    public string Summary()
    {
        var lines = new List<string> { "Advisor insights", Period, Coverage, Footnote };
        foreach (var p in Patterns)
        {
            lines.Add("");
            lines.Add($"{p.Rule.Title} · {p.Rule.Reference}");
            if (p.Rule.Difference != null) lines.Add(p.Rule.Difference);
            lines.Add(p.Summary);
            if (p.Coverage != null) lines.Add(p.Coverage);
            if (p.Current.Complete >= 2 && p.Previous.Complete >= 2) lines.Add(p.Comparison);
            if (p.WeekSplit != null) lines.Add(p.WeekSplit);
            if (p.Gap != null) lines.Add(p.Gap);
            if (p.Rule.PerMeal) lines.Add(p.Scale);
        }
        lines.Add("");
        lines.Add(Meaning);
        return string.Join(Environment.NewLine, lines);
    }
}
