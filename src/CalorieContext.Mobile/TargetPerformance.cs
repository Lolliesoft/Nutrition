namespace CalorieContext.Mobile;

// Budget is the sum of seven dated calorie targets. A gap in targets or an unquantified
// entry must never look like spendable calories. Averages use complete logged days only.
internal sealed record CalorieBudget(double? Target, double? Logged, int TargetDays, int LoggedDays,
    int PartialDays, TrendAverage Average)
{
    internal double? Balance => PartialDays == 0 ? Target - (Logged ?? 0) : null;
    internal static CalorieBudget From(IReadOnlyList<TrendDay> week)
    {
        if (week.Count != 7) throw new ArgumentException("Choose a seven-day period.");
        var targets = week.Where(d => d.Plan.Targets.Calories > 0).ToArray();
        var logged = week.Where(d => d.HasEntries).ToArray();
        return new(targets.Length == 7 ? targets.Sum(d => d.Plan.Targets.Calories!.Value) : null,
            logged.Any(d => d.Calories.KnownEntries > 0) ? logged.Sum(d => d.Calories.KnownTotal) : null,
            targets.Length, logged.Length, logged.Count(d => !d.Calories.IsComplete),
            TrendAverage.FromCompleteDays(logged.Select(d => d.Calories)));
    }
}

internal sealed record TargetWeekMetric(GoalRow Row, WaterUnit Unit)
{
    private readonly GoalCell[] paired = Row.Cells.Where(c => c.Amount.HasValue && c.Target > 0).ToArray();
    internal int Count => paired.Length;
    internal double? LoggedMean => paired.Average(c => c.Amount);
    internal double? TargetMean => paired.Average(c => c.Target);
    internal int Met => paired.Count(c => Row.Name == "Calories"
        ? c.Mark is GoalMark.Below or GoalMark.At : c.Mark is GoalMark.At or GoalMark.Above);
    internal string Format(double? amount) => amount is not double value ? "—" : Row.Name switch
    {
        "Water" => Unit.Format((long)Math.Round(value, MidpointRounding.AwayFromZero)),
        "Calories" => Nutrition.FormatCalories(value),
        _ => Nutrition.FormatGrams(value)
    };

    internal string Difference(double? logged, double? target)
    {
        if (target is not > 0 || logged == null) return "—";
        double diff = Math.Round(logged.Value - target.Value, Row.Name == "Water" ? 0 : 1, MidpointRounding.AwayFromZero);
        return diff == 0 ? "On target" : $"{Format(Math.Abs(diff))} {(diff > 0 ? "over" : "under")}";
    }
}

internal sealed record TargetPerformance(ReviewPeriod Period, CalorieBudget Budget, TargetWeekMetric[] Comparisons)
{
    internal static TargetPerformance From(RecapData recap) => new(recap.Period, CalorieBudget.From(recap.Days),
        GoalRow.Create(recap.Days, recap.Water, recap.Unit, null)
            .Select(row => new TargetWeekMetric(row, recap.Unit)).ToArray());
}
