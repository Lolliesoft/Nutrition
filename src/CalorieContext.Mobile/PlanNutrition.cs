namespace CalorieContext.Mobile;

// A planning view uses the same logged + draft totals as Day plan. A food can
// have complete calories and unknown protein, so coverage belongs to each metric.
internal sealed record PlanMetric(string Name, string Unit, Func<DiaryDaySummary, DiaryProgress> Read,
    Func<Nutrition, double?> Portion)
{
    internal static readonly PlanMetric Calories = new("Calories", "kcal", s => s.Calories, n => n.Calories);
    internal static readonly PlanMetric Protein = new("Protein", "g", s => s.Protein, n => n.Protein);
    internal static readonly PlanMetric Carbs = new("Carbs", "g", s => s.Carbs, n => n.Carbs);
    internal static readonly PlanMetric Fat = new("Fat", "g", s => s.Fat, n => n.Fat);
    internal static IReadOnlyList<PlanMetric> All { get; } = [Calories, Protein, Carbs, Fat];

    internal TrendAverage Average(IEnumerable<MealPlanWeekDay> week) =>
        TrendAverage.FromCompleteDays(week.Select(day => Read(day.Projection).Logged));

    internal string Format(double value) => DiaryTargets.Format(value, Unit);

    internal static double? Balance(DiaryProgress progress)
    {
        if (progress.Remaining is not double amount)
            return null;
        // Avoid labelling fractional servings that sum to the target as over.
        return Math.Abs(amount) <= progress.Target!.Value * 1e-12 ? 0 : amount;
    }

    internal string? BalanceText(DiaryProgress progress) => Balance(progress) switch
    {
        0 => "At target",
        double amount => $"{Format(Math.Abs(amount))} {(amount > 0 ? "left" : "over")}",
        _ => null
    };

    internal DiaryProgress After(DiaryDaySummary day, Nutrition portion)
    {
        var (logged, target) = Read(day);
        var combined = logged with { EntryCount = logged.EntryCount + 1 };
        if (Portion(portion) is double value && double.IsFinite(value) && value >= 0)
            combined = combined with { KnownTotal = logged.KnownTotal + value, KnownEntries = logged.KnownEntries + 1 };
        return new(combined, target);
    }

    internal string ProjectedAmount(LoggedNutrient total) => total switch
    {
        { EntryCount: 0 } => "—",
        { Subtotal: double amount, IsComplete: true } => Format(amount),
        { Subtotal: double amount } => $"{Format(amount)} known",
        _ => "Unavailable"
    };

    internal PlanImpact Impact(DiaryProgress projected)
    {
        if (projected.Logged.Subtotal is not double amount)
            return new(Name, "—", "No data");
        string note = BalanceText(projected) ?? (projected.Logged.IsComplete ? "No target" : "Partial data");
        return new(Name, Format(amount), note);
    }
}

internal sealed record RecipePlanPreview(DiaryDaySummary Day, Nutrition Portion)
{
    internal bool FitsCalories => PlanMetric.Balance(PlanMetric.Calories.After(Day, Portion)) is >= 0;

    internal string Description
    {
        get
        {
            string energy = Portion.Calories is double calories && double.IsFinite(calories)
                ? PlanMetric.Calories.Format(calories) : "Calories unknown";
            string protein = Portion.Protein is double grams && double.IsFinite(grams)
                ? $"{PlanMetric.Protein.Format(grams)} protein" : "Protein unknown";
            return $"{energy} · {protein}";
        }
    }

    internal PlanImpact[] Impact() => PlanMetric.All.Select(metric => metric.Impact(metric.After(Day, Portion))).ToArray();
}

internal sealed record PlanImpact(string Name, string Amount, string Balance);
