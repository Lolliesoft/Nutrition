using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record NutrientSource(DiaryEntry Food, double? Value, string Unit, double? Share)
{
    public string Name => Food.Name;
    public string Portion => Food.SourceName is string source ? $"{Food.Description} · {source}" : Food.Description;
    public string Amount => Value is double value ? DiaryTargets.Format(value, Unit) : "Unknown";
    public bool HasShare => Share.HasValue;
    public double Bar => Share ?? 0;
}

internal sealed record NutrientSources(IReadOnlyList<NutrientSource> Foods, string Total, string Coverage, string? Reference)
{
    internal static NutrientSources Describe(HealthOverview health, NutrientGoal goal, string? meal)
    {
        var nutrient = goal.Nutrient;
        var entries = health.Entries.Where(entry => meal is null || entry.Meal == meal).ToArray();
        var logged = LoggedNutrient.ForDay(entries, nutrient);
        var rows = entries.Select(food =>
        {
            var amount = EnergyBalance.Known(nutrient.Read(food.Nutrition));
            if (amount < 0) amount = null;
            double? share = logged.Subtotal is > 0 ? amount / logged.Subtotal : null;
            return new NutrientSource(food, amount, nutrient.Unit, share);
        }).OrderByDescending(row => row.Value).ToArray();
        string total = logged.Subtotal is double sum && entries.Length > 0
            ? DiaryTargets.Format(sum, nutrient.Unit) : "Unavailable";
        string coverage = $"{logged.KnownEntries} of {entries.Length} {(entries.Length == 1 ? "food" : "foods")} with data";
        if (!logged.IsComplete) coverage += " · Unknown amounts are excluded.";
        string? reference = meal is null ? goal.Description :
            nutrient == AdvisorNutrient.MealCarbs && health.Advisor.MealCarbs is { Enabled: true, Target: double limit }
            ? $"Meal target {DiaryTargets.Format(limit, nutrient.Unit)}" : null;
        double? target = meal is null ? goal.Reference : health.Advisor.MealCarbs.Target;
        if (reference is not null && target is double value && entries.Length > 0 && logged.Subtotal is double known)
        {
            if (known > value)
                reference += $" · {DiaryTargets.Format(known - value, nutrient.Unit)} over" + (logged.IsComplete ? "" : " from known amounts alone");
            else if (!logged.IsComplete) reference += " · Comparison incomplete";
            else if (known == value) reference += " · At reference";
            else reference += $" · {DiaryTargets.Format(value - known, nutrient.Unit)} below";
        }
        return new(rows, (logged.IsComplete ? "Total · " : "Known · ") + total, coverage, reference);
    }
}
