namespace CalorieContext.Mobile;

internal sealed record HomeOverview(DateOnly Day, DiaryDaySummary Food, WaterDay Water)
{
    internal DashboardEnergy Energy => DashboardEnergy.From(Food.Calories);
    internal string Calories => Energy.Balance is double left ? $"{Math.Abs(left):N0}"
        : Food.Calories.Logged.Subtotal is double amount ? $"{amount:N0}" : "—";
    internal string Caption => !Food.Calories.Logged.IsComplete ? "kcal partial"
        : !Food.Calories.HasTarget ? "kcal logged" : Energy.State == EnergyState.Over ? "kcal over" : "kcal left";
    internal (string Number, string Label) Display(bool consumed) =>
        consumed && Food.Calories.Logged.IsComplete && Food.Calories.Logged.Subtotal is double total
            ? ($"{total:N0}", "kcal logged") : (Calories, Caption);

    internal static string Macro(DiaryProgress progress) => progress.Logged.Subtotal is double total
        ? $"{total:0.#} g" + (progress.Logged.IsComplete ? "" : " known") : "—";

    internal string Summary(WidgetOptions options, bool compact)
    {
        if (!options.Totals) return "";
        var (number, label) = Display(options.Consumed);
        var parts = new List<string> { Day.ToString("D"), $"{number} {label}" };
        if (!compact)
        {
            if (options.Protein) Describe(PlanMetric.Protein);
            if (options.Carbs) Describe(PlanMetric.Carbs);
            if (options.Fat) Describe(PlanMetric.Fat);
        }
        return string.Join(". ", parts);

        void Describe(PlanMetric metric)
        {
            var progress = metric.Read(Food);
            parts.Add($"{metric.Name} {Macro(progress)}");
            if (progress.HasTarget) parts.Add($"Target {metric.Format(progress.Target!.Value)}");
            if (metric.BalanceText(progress) is string balance) parts.Add(balance);
            if (!progress.Logged.IsComplete)
                parts.Add($"{progress.Logged.KnownEntries} of {progress.Logged.EntryCount} foods with data");
        }
    }

    internal string WaterSummary => Water.Goal is > 0
        ? $"Water {WaterTotal} of {Water.Unit.Format(Water.Goal.Value)}, {Water.Percentage}"
        : $"Water {WaterTotal}. No goal";
    internal string Drink => Water.Unit.Format(Water.Unit.QuickAmount());
    internal string WaterTotal => Water.Unit.Format(Water.Millilitres);
}

internal sealed partial class DiaryStore
{
    // No drafts, diary dates selected in the UI, health records, or Health Connect queries.
    internal HomeOverview ReadHomeOverview(DateOnly today)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var plan = PlanFor(db, tx, today);
        var food = DiaryDaySummary.Totals(ReadDay(db, today, tx), plan.Targets, []);
        return new(today, food, ReadWaterDay(db, tx, today, plan));
    }
}
