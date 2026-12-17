namespace CalorieContext.Mobile;

internal sealed record ImpactLine(string Name, string Unit, LoggedNutrient Before, LoggedNutrient Portion,
    LoggedNutrient After, double? Target, bool IsLimit, string? Contributor, string[] Missing)
{
    private string Format(LoggedNutrient value) => value.Subtotal is not double amount ? "—"
        : DiaryTargets.Format(amount, Unit) + (value.IsComplete ? "" : "*");
    public string Change => $"{Format(Before)}  →  {Format(After)}";
    public string Added => $"Meal · {Format(Portion)}";
    public string Metric => Name;
    public bool HasContributor => Contributor != null;
    public string? TopFood => Contributor;
    public bool HasGaps => Missing.Length > 0;
    public string Coverage => $"Missing · {string.Join(", ", Missing)}";
    public bool HasReference => Target > 0;
    public string Comparison
    {
        get
        {
            if (Target is not double goal || goal <= 0) return "";
            var reference = $"{(IsLimit ? "Limit" : "Target")} · {DiaryTargets.Format(goal, Unit)}";
            if (!After.IsComplete || After.Subtotal is not double total) return reference + " · Incomplete";
            double delta = total - goal;
            if (Math.Abs(delta) <= 1e-9) return reference + " · At reference";
            return reference + $" · {DiaryTargets.Format(Math.Abs(delta), Unit)} {(delta > 0 ? "above" : "below")}";
        }
    }
}

internal sealed record MealImpact(DateOnly Day, string Meal, bool Planned, ImpactLine[] Rows, PlanReview Checks)
{
    internal static MealImpact Create(IReadOnlyList<DiaryEntry> before, IReadOnlyList<DiaryEntry> foods,
        DiaryTargets targets, IReadOnlyList<DiaryNutrient> tracked, HealthAdvisorSettings advisor, PlanReview checks, bool plan)
    {
        var all = before.Concat(foods).ToArray();
        var goals = NutrientGoal.ForAdvisor(advisor);
        var metrics = new List<ImpactLine>();
        Add("Calories", "kcal", n => n.Calories, targets.Calories);
        Add("Protein", "g", n => n.Protein, advisor.Kidney.Enabled ? null : targets.Protein);
        Add("Carbs", "g", n => n.Carbs, targets.Carbs);
        Add("Fat", "g", n => n.Fat, targets.Fat);
        foreach (var field in tracked)
            Add(field.Name, field.Unit, field.Read);
        foreach (var goal in goals.Where(g => g.Reference > 0))
            if (!metrics.Any(m => m.Name == goal.Nutrient.DisplayName))
                Add(goal.Nutrient.DisplayName, goal.Nutrient.Unit, goal.Nutrient.Read);
        return new(foods[0].Day, foods[0].Meal, plan, metrics.ToArray(), checks);

        void Add(string name, string unit, Func<Nutrition, double?> read, double? target = null)
        {
            var reference = goals.FirstOrDefault(g => g.Nutrient.DisplayName == name);
            var largest = foods.Select(f => (f.Name, Value: read(f.Nutrition))).Where(x => x.Value > 0).OrderByDescending(x => x.Value).FirstOrDefault();
            string? contributor = largest.Value is double value
                ? $"Most in meal · {largest.Name} ({DiaryTargets.Format(value, unit)})" : null;
            var missing = all.Where(f => read(f.Nutrition) == null).Select(f => f.Name).Distinct().ToArray();
            metrics.Add(new(name, unit, LoggedNutrient.ForDay(before, read), LoggedNutrient.ForDay(foods, read),
                LoggedNutrient.ForDay(all, read), reference?.Reference ?? target, reference?.IsLimit == true, contributor, missing));
        }
    }
}

internal sealed partial class DiaryStore
{
    internal MealImpact[] ReadMealImpacts(DateOnly day)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var plan = ReadMealPlan(db, tx, day);
        var advisor = ReadHealthAdvisorSettings(db, tx);
        var marked = ReadProblemFoods(cmd).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var tracked = ReadDiaryNutrients(db, tx);
        return plan.Logged.GroupBy(e => e.Meal).OrderBy(g => Array.IndexOf(DiaryEntry.Meals.ToArray(), g.Key))
            .Select(group =>
            {
                var foods = group.ToArray();
                var rest = plan.Logged.Where(e => e.Meal != group.Key).ToArray();
                var checks = PlanReview.Create(new(foods, rest, plan.Targets), advisor, marked);
                return MealImpact.Create(rest, foods, plan.Targets, tracked, advisor, checks, false);
            }).ToArray();
    }
}
