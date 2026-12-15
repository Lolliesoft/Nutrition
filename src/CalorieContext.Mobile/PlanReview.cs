using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record PlanReview(IReadOnlyList<string> Alerts, IReadOnlyList<string> Details)
{
    internal string Heading => Alerts.Count > 0 ? $"Health Advisor · {Alerts.Count} to review"
        : Details.Count > 0 ? "Health Advisor · View checks" : "Health Advisor · Set up checks";

    internal string Report => string.Join("\n\n", Alerts.Concat(Details));
    internal string BeforeLogging => Alerts.Count == 0 ? "" :
        "\n\nHealth Advisor · Projected day\n" + string.Join("\n", Alerts);

    // Scope affects food-specific checks. Daily and per-meal comparisons always include
    // everything already logged and all remaining plans, even when logging just one meal.
    internal static PlanReview Create(MealPlan plan, HealthAdvisorSettings advisor,
        IReadOnlySet<string> marked, string? meal = null)
    {
        var alerts = new List<string>();
        var details = new List<string>();
        var foods = plan.Draft.Where(f => meal == null || f.Meal == meal).ToArray();
        if (foods.Length == 0)
            return new(alerts, details);
        var all = plan.ProjectedEntries();
        if (advisor.Sodium.Enabled)
            Daily(AdvisorNutrient.Sodium, advisor.Sodium.Target);
        if (advisor.SaturatedFat.Enabled)
            Daily(AdvisorNutrient.SaturatedFat, advisor.SaturatedFat.Target);
        foreach (var (nutrient, limit) in advisor.Kidney.Nutrients)
            Daily(nutrient, limit);
        if (advisor.MealCarbs.Enabled)
            foreach (string name in foods.Select(f => f.Meal).Distinct())
                Compare($"{name} carbs", "g", LoggedNutrient.ForMealCarbs(all, name), advisor.MealCarbs.Target);

        bool reviewLabels = advisor.Labels.Enabled || advisor.Care.Conditions != CareCondition.None || advisor.Care.Safety.Enabled;
        var logged = LoggedNutrient.ForDay(plan.Logged, AdvisorNutrient.SaturatedFat);
        foreach (var food in foods)
        {
            string title = $"{food.Meal} · {food.Name}";
            if (ProblemFood.KeyFor(food) is string key && marked.Contains(key))
                alerts.Add($"{title} — marked as a problem food");
            if (!reviewLabels)
                continue;
            var review = PackageLabelReview.Create(advisor, food.Name, food.Nutrition,
                food.FoodId.HasValue, logged.IsComplete ? logged.Subtotal : null);
            foreach (var group in review.Checks.GroupBy(check => check.IsAlert))
            {
                var lines = group.Select(check => $"{check.Name} · {check.Summary}");
                (group.Key ? alerts : details).Add($"{title}\n" + string.Join("\n", lines));
            }
        }
        return new(alerts, details);

        void Daily(AdvisorNutrient nutrient, double? target) =>
            Compare(nutrient.DisplayName, nutrient.Unit, LoggedNutrient.ForDay(all, nutrient), target);

        void Compare(string name, string unit, LoggedNutrient total, double? target)
        {
            string amount = total.Subtotal is double value ? DiaryTargets.Format(value, unit) : "Unavailable";
            if (!total.IsComplete && total.KnownEntries > 0)
                amount += $" · {total.KnownEntries}/{total.EntryCount} foods reported";
            bool over = target.HasValue && total.Subtotal > target;
            if (target is double goal)
                amount += $" · {(over ? "above" : "reference")} {DiaryTargets.Format(goal, unit)}";
            (over ? alerts : details).Add($"{name} · {amount}");
        }
    }
}

internal sealed partial class DiaryStore
{
    internal (MealPlan Plan, HealthAdvisorSettings Settings, PlanReview Review) ReadReviewedPlan(DateOnly day, string? meal = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var plan = ReadMealPlan(db, transaction, day);
        var settings = ReadHealthAdvisorSettings(db, transaction);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var marked = ReadProblemFoods(command).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        return (plan, settings, PlanReview.Create(plan, settings, marked, meal));
    }
}
