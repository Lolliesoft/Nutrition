namespace CalorieContext.Mobile;

internal sealed record PlanComparisonDay(DateOnly Day, IReadOnlyList<DiaryEntry> Saved,
    IReadOnlyList<DiaryEntry> Draft, IReadOnlyList<DiaryEntry> Actual)
{
    internal IReadOnlyList<DiaryEntry> Planned => Saved.Count > 0 ? Saved : Draft;
    internal bool Paired => Planned.Count > 0 && Actual.Count > 0;
    internal string Source => Saved.Count > 0 ? "Saved plan" : Draft.Count > 0 ? "Live draft" : "No plan";
    internal bool CanSave => Saved.Count == 0 && Draft.Count > 0;
    internal bool HasFood => Planned.Count > 0 || Actual.Count > 0;

    internal WeekAverage[] Compare(IEnumerable<DiaryNutrient> fields) => fields.Select(field =>
        new WeekAverage(field, null, Complete(Planned, field), Complete(Actual, field), null)).ToArray();

    internal static double? Complete(IReadOnlyList<DiaryEntry> foods, DiaryNutrient field)
    {
        if (foods.Count == 0) return null;
        var nutrient = LoggedNutrient.ForDay(foods, field.Read);
        return nutrient.IsComplete ? nutrient.Subtotal : null;
    }

    internal IEnumerable<MealComparison> Meals()
    {
        var plan = Planned.ToLookup(f => f.Meal);
        var log = Actual.ToLookup(f => f.Meal);
        foreach (var meal in DiaryEntry.MealChoices(Planned.Concat(Actual)))
            if (plan.Contains(meal) || log.Contains(meal))
                yield return new(meal, plan[meal].ToArray(), log[meal].ToArray());
    }
}

internal sealed record MealComparison(string Name, DiaryEntry[] Planned, DiaryEntry[] Actual)
{
    internal string Status => Planned.Length == 0 ? "Extra" : Actual.Length == 0 ? "Not logged" :
        new PlannedMeal(Planned[0].Day, Name, Planned.Select(f => f with { LeftoverId = null }).ToArray())
            .SamePortions(Actual) ? "As planned" : "Changed";
}

internal sealed record PlanComparison(MealPlanWeek Range, PlanComparisonDay[] Days, DiaryNutrient[] Fields,
    int Generation)
{
    // Only compare dates that reported this metric on both sides. A measured zero
    // is different from a missing label, a missing plan or an unlogged date.
    internal WeekAverage[] Averages() => Fields.Select(field =>
    {
        var pairs = Days.Where(d => d.Paired).Select(d => (
            Plan: PlanComparisonDay.Complete(d.Planned, field),
            Actual: PlanComparisonDay.Complete(d.Actual, field)))
            .Where(pair => pair.Plan.HasValue && pair.Actual.HasValue).ToArray();
        return new WeekAverage(field, pairs.Length, pairs.Average(p => p.Plan), pairs.Average(p => p.Actual), null);
    }).ToArray();
}
