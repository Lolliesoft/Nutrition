using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed record HealthDiaryFood(Nutrients Nutrition, bool Linked, bool Marked)
{
    public string Name { get; init; } = "";
    public string Meal { get; init; } = "";
}

internal sealed class HealthDiaryDay
{
    public List<HealthDiaryFood> Foods { get; } = [];
    public double? Water { get; set; }
    public CheckIn? CheckIn { get; set; }
}

internal readonly record struct HealthDayValue(double? Amount, int Covered = 0, int Entries = 0)
{
    public bool Complete => Amount.HasValue && Covered == Entries;
}

internal enum HealthDayStatus { Unlogged, Unknown, Partial, Recorded, WithinBudget, OverBudget, BelowMinimum, MetMinimum }

internal sealed record HealthMetric(string Label, string Unit, Func<HealthDiaryDay?, HealthDayValue> Measure,
    string? Coverage = "with a value", double? Goal = null, bool Minimum = false, string? Note = null)
{
    public HealthDayStatus Status(HealthDayValue value) => value.Amount switch
    {
        null => value.Entries == 0 ? HealthDayStatus.Unlogged : HealthDayStatus.Unknown,
        _ when !value.Complete => HealthDayStatus.Partial,
        double amount when Goal is double goal => CompareWithGoal(HealthAdvisor.TargetRemaining(goal, amount)),
        _ => HealthDayStatus.Recorded
    };

    private HealthDayStatus CompareWithGoal(double remaining) => Minimum
        ? remaining > 0 ? HealthDayStatus.BelowMinimum : HealthDayStatus.MetMinimum
        : remaining < 0 ? HealthDayStatus.OverBudget : HealthDayStatus.WithinBudget;
}

internal sealed record HealthDashboardCondition(string Label, HealthMetric[] Metrics);

internal static class HealthDashboard
{
    public static HealthDashboardCondition[] Conditions(HealthProfile profile, double? waterGoal, double? fiberGoal)
    {
        var sodium = Nutrient("Sodium", "mg", n => n.Sodium, profile.SodiumBudget);
        var saturatedFat = Nutrient("Saturated fat", "g", n => n.SatFat, profile.SaturatedFatBudget);
        var addedSugar = Nutrient("Added sugars", "g", n => n.AddedSugars,
            note: "Shows added sugars recorded from USDA or package labels. Use Food label to fill in missing amounts for future entries.");
        var fiber = Nutrient("Fiber", "g", n => n.Fiber, fiberGoal, minimum: true);
        var problemFoods = new HealthMetric("Problem Foods", "entries", ProblemFoodCount, "linked to a food",
            Note: "Counts logged entries that match your current Problem Foods list. Older entries may lack a food link.");
        var conditions = new List<HealthDashboardCondition>();
        if (profile.Liver) conditions.Add(new("Fatty liver", [saturatedFat, addedSugar, Nutrient("Total sugars", "g", n => n.Sugar)]));
        if (profile.Stones) conditions.Add(new("Kidney stones", [sodium,
            Nutrient("Calcium", "mg", n => n.Calcium, profile.CalciumTarget, minimum: true),
            Nutrient("Estimated oxalate", "mg", n => n.Oxalate, coverage: "with an estimate",
                note: "Estimates are saved for matched foods. Partial values show the subtotal from entries with an estimate."),
            new("Water", "cups", day => new(Nonnegative(day?.Water)), null, Goal(waterGoal), Minimum: true)]));
        if (profile.Cardiovascular) conditions.Add(new("Cardiovascular health", [sodium, saturatedFat,
            Nutrient("Dietary cholesterol", "mg", n => n.Cholesterol), fiber]));
        if (profile.Hyperlipidemia) conditions.Add(new("High cholesterol or triglycerides", [saturatedFat, addedSugar,
            Nutrient("Dietary cholesterol", "mg", n => n.Cholesterol), fiber]));
        if (profile.ChronicKidneyDisease) conditions.Add(new("Chronic kidney disease (CKD)", [
            Nutrient("Potassium", "mg", n => n.Potassium, profile.KidneyPotassiumBudget,
                note: "Partial subtotals show entries with a recorded potassium value. Comparisons use complete daily totals and your prescribed maximum."),
            Nutrient("Phosphorus", "mg", n => n.Phosphorus, profile.KidneyPhosphorusBudget,
                note: "Partial subtotals show entries with a recorded phosphorus value. Comparisons use complete daily totals and your prescribed maximum."),
            sodium, Nutrient("Protein", "g", n => n.Protein, profile.KidneyProteinBudget)]));
        if (profile.HighBloodPressure) conditions.Add(new("High blood pressure", [sodium]));
        if (profile.Diabetes) conditions.Add(new("Diabetes", [Nutrient("Carbohydrates", "g", n => n.Carbs, profile.CarbohydrateBudget), addedSugar, fiber]));
        if (profile.Digestive) conditions.Add(new("Digestive tolerance", [problemFoods, fiber]));
        if (profile.Ibs) conditions.Add(new("Irritable bowel syndrome (IBS)", [problemFoods, fiber]));
        if (profile.Ibd) conditions.Add(new("Inflammatory bowel disease (IBD)", [problemFoods, fiber]));
        if (profile.Reflux) conditions.Add(new("Acid reflux (GERD)", [problemFoods]));
        if (profile.LactoseIntolerance) conditions.Add(new("Lactose intolerance", [problemFoods]));
        return conditions.ToArray();
    }

    public static ReportTrend Trend(HealthMetric metric, ReportRange range, IReadOnlyList<HealthDayValue> days)
    {
        var complete = new Dictionary<int, double>();
        var partial = new Dictionary<int, double>();
        for (int i = 0; i < days.Count; i++)
        {
            var day = days[i];
            if (day.Amount is double value) (day.Complete ? complete : partial).Add(i, value);
        }

        var series = new List<PlotSeries> { new("Logged total", "Accent", PlotStyle.Line, complete) };
        if (partial.Count > 0) series.Add(new("Partial subtotal", "WarningText", PlotStyle.Points, partial));
        if (metric.Goal is double goal)
            series.Add(new(metric.Minimum ? "Daily minimum" : "Daily budget", "InfoText", PlotStyle.Dashed,
                new Dictionary<int, double>(), goal));
        return new(range, null, metric.Unit, series.ToArray());
    }

    static HealthMetric Nutrient(string label, string unit, Func<Nutrients, double?> amount, double? goal = null,
        bool minimum = false, string coverage = "with a value", string? note = null) =>
        new(label, unit, day => NutrientTotal(day, amount), coverage, Goal(goal), minimum, note);

    static HealthDayValue NutrientTotal(HealthDiaryDay? day, Func<Nutrients, double?> amount)
    {
        if (day is null) return default;
        double sum = 0;
        int covered = 0;
        foreach (var food in day.Foods)
        {
            if (Nonnegative(amount(food.Nutrition)) is not double value) continue;
            sum += value;
            covered++;
        }
        return new(covered > 0 ? Nonnegative(sum) : null, covered, day.Foods.Count);
    }

    static HealthDayValue ProblemFoodCount(HealthDiaryDay? day)
    {
        if (day is null) return default;
        var linked = day.Foods.Where(food => food.Linked).ToArray();
        return new(linked.Length == 0 ? null : linked.Count(food => food.Marked), linked.Length, day.Foods.Count);
    }

    static double? Nonnegative(double? value) => value is double amount && amount >= 0 && double.IsFinite(amount) ? amount : null;
    static double? Goal(double? value) => value is > 0 ? Nonnegative(value) : null;
}
