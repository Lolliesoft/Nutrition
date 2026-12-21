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
