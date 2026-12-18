namespace CalorieContext.Mobile;

internal enum WeekMethod { Balanced, AdjustPortions, SwapMeals }

internal sealed record PortionResult(DiaryEntry[] Foods, PlanReview Checks, WeekSuggestion? Pick, string? Block)
{
    internal bool Allowed => Pick != null && Block == null;
}

// Values sent by the editor are quantities in the recorded unit. Never accept a
// nutrient total or a new food identity from a slider or a saved preview.
internal sealed class PortionAdjustment
{
    internal const string Key = "portion";
    private readonly MealSwapMenu menu;
    private readonly Nutrition day;
    private readonly Nutrition meal;
    internal PlannedMeal Original => menu.Original;
    internal DiaryTargets Targets => menu.Plan.Targets;
    internal double?[] Amounts => Original.Foods.Select(Amount).ToArray();
    internal static double? Amount(DiaryEntry f) => f.Grams ?? (f.HasPortion ? f.Quantity : null);
    internal static string Unit(DiaryEntry f) => f.Grams.HasValue ? "g" : "servings";

    private PortionAdjustment(MealSwapMenu menu)
    {
        this.menu = menu;
        day = Recipe.TotalOf(menu.Plan.ProjectedEntries(), f => f.Nutrition);
        meal = menu.Original.Total;
    }

    internal static PortionAdjustment? Create(MealSwapMenu menu)
    {
        var foods = menu.Original.Foods;
        if (menu.Original.Day < menu.Today || !foods.Any(f => Amount(f) > 0) ||
            !menu.Plan.Draft.Where(f => f.Meal == menu.Original.Meal).SequenceEqual(foods) ||
            menu.IngredientsFor(foods, verifySnapshot: true) == null) return null;
        return new(menu);
    }

    internal PortionResult? Evaluate(IReadOnlyList<double?> amounts)
    {
        if (amounts.Count != Original.Foods.Length) return null;
        var foods = new DiaryEntry[amounts.Count];
        var edits = new List<string>();
        for (int i = 0; i < amounts.Count; i++)
        {
            var food = Original.Foods[i];
            var basis = Amount(food);
            if (basis == amounts[i])
            {
                foods[i] = food with { Id = 0 };
                continue;
            }
            if (basis is not > 0 || amounts[i] is not double amount || amount <= 0 ||
                !double.IsFinite(amount) || !double.IsFinite(amount / basis.Value)) return null;
            bool grams = food.Grams.HasValue;
            var nutrition = food.Nutrition.Details.RecipeId is string recipeId
                ? menu.Recipes[recipeId].ForDiary(food.Day, food.Meal, menu.Recipes[recipeId].BatchNutrition,
                    amount, grams ? PortionUnit.Grams : PortionUnit.Servings).Nutrition
                : food.Nutrition.Scale(amount / basis.Value);
            if (!Recipe.HasFiniteAmounts(nutrition)) return null;
            foods[i] = food with { Id = 0, Nutrition = nutrition, Grams = grams ? amount : null,
                Quantity = grams ? null : amount };
            edits.Add($"{food.Name} · {food.PortionDescription} → {foods[i].PortionDescription}");
        }
        var parts = menu.IngredientsFor(foods, verifySnapshot: false);
        if (parts == null || parts.Any(f => !Recipe.HasFiniteAmounts(f.Nutrition))) return null;
        var checks = menu.Check(menu.Plan, parts, Original.Day);
        var total = Recipe.TotalOf(foods, f => f.Nutrition);
        if (edits.Count == 0 || Original.SamePortions(foods))
            return new(foods, checks, null, "Change a portion to include this meal.");
        if (checks.Alerts.Count != 0)
            return new(foods, checks, null, "Review the Health Advisor alerts before continuing.");
        if (WeeklyImprovements.MissingRequired(total, Targets, menu.Advisor))
            return new(foods, checks, null, "Missing nutrition for a calorie target or an active limit.");
        string? notice = menu.MissingLabels(parts) ? "Incomplete ingredients · check labels"
            : WeeklyImprovements.MissingNutrition(total) ? "Some nutrients are missing" : null;
        var choice = new MealAlternative(Key, $"{Original.Meal} portions", string.Join("\n", edits), foods, parts,
            0, "", 0, 0, notice);
        string reason = total.Calories - meal.Calories is double kcal && Math.Abs(kcal) >= 0.005
            ? $"{(kcal > 0 ? "+" : "−")}{DiaryTargets.Format(Math.Abs(kcal), "kcal")} for this meal" : "Custom portions";
        return new(foods, checks, new(Original, choice, reason, 0), null);
    }

    internal WeekAverage[] Compare(PortionResult result, IEnumerable<DiaryNutrient> fields)
    {
        var next = menu.Plan.Logged.Concat(menu.Plan.Draft.Where(f => f.Meal != Original.Meal))
            .Concat(result.Foods).ToArray();
        var after = Recipe.TotalOf(next, f => f.Nutrition);
        return fields.Select(field => new WeekAverage(field, null, field.Read(day), field.Read(after),
            WeekAverage.TargetFor(field, Targets))).ToArray();
    }

    // Fit the projected day, including logged food and unedited meals. Each step
    // starts from the original quantities. Only automatic suggestions are bounded
    // to half through one and a half times the planned amount.
    internal WeekSuggestion? Suggest(WeekFocus focus, CancellationToken token, IReadOnlySet<long>? locked = null)
    {
        var goals = new List<(DiaryNutrient Field, double Start, double? Target, double Weight)>();
        void Add(DiaryNutrient field, double? target, double weight)
        {
            double? start = field.Read(target > 0 ? day : meal);
            if (start.HasValue && (target > 0 || focus != WeekFocus.Balanced && focus != WeekFocus.Calories))
                goals.Add((field, start.Value, target, weight));
        }

        if (focus is WeekFocus.Balanced or WeekFocus.Calories)
            Add(SwapGoal.Calories, Targets.Calories, 2);
        if (focus is WeekFocus.Balanced or WeekFocus.Protein)
            Add(DiaryNutrient.Macros[0], Targets.Protein, 2);
        if (focus == WeekFocus.Balanced)
        {
            Add(DiaryNutrient.Macros[1], Targets.Carbs, 1);
            Add(DiaryNutrient.Macros[2], Targets.Fat, 1);
        }
        if (focus == WeekFocus.Fibre) Add(DiaryNutrient.Optional.Single(f => f.Name == "Fibre"), null, 1);
        if (focus == WeekFocus.Sodium) Add(DiaryNutrient.Optional[0], null, -1);
        if (focus == WeekFocus.SaturatedFat) Add(DiaryNutrient.Optional[1], null, -1);
        if (goals.Count == 0) return null;

        var proposed = Amounts;
        var totals = goals.Select(g => g.Start).ToArray();
        double score = 0;
        for (int i = 0; i < Original.Foods.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = Original.Foods[i];
            if (locked?.Contains(entry.Id) == true) continue;
            if (Amount(entry) is not double amount || amount <= 0) continue;
            var values = goals.Select(g => g.Field.Read(entry.Nutrition) ?? 0).ToArray();
            var alternatives = new List<double> { .75, 1.25, .5, 1.5 };
            for (int j = 0; j < goals.Count; j++)
                if (goals[j].Target is double target && values[j] > 0)
                    alternatives.Add(1 + (target - totals[j]) / values[j]);

            double best = 0, chosen = amount;
            foreach (double ratio in alternatives)
            {
                double step = entry.Grams.HasValue ? (amount >= 2 ? 1 : 0.01) : (amount >= .5 ? .25 : .01);
                double next = Math.Round(amount * ratio / step) * step;
                if (next < amount * .5 || next > amount * 1.5 || next == amount || !double.IsFinite(next)) continue;
                double gain = 0;
                for (int j = 0; j < goals.Count; j++)
                {
                    var g = goals[j];
                    double delta = values[j] * (next / amount - 1);
                    if (focus == WeekFocus.Protein && delta <= 0) continue;
                    gain += g.Weight * (g.Target is > 0 ? (Math.Abs(g.Target.Value - totals[j])
                        - Math.Abs(g.Target.Value - totals[j] - delta)) / g.Target.Value
                        : delta / Math.Max(1, g.Start));
                }
                if (gain > best + 1e-8) (best, chosen) = (gain, next);
            }
            if (chosen == amount) continue;
            proposed[i] = chosen;
            score += best;
            for (int j = 0; j < goals.Count; j++) totals[j] += values[j] * (chosen / amount - 1);
        }
        if (score <= 0 || Evaluate(proposed)?.Pick is not { } pick) return null;
        var improvements = goals.Select((g, i) =>
        {
            double delta = totals[i] - g.Start;
            double gain = g.Target is > 0 ? Math.Abs(g.Target.Value - g.Start) - Math.Abs(g.Target.Value - totals[i])
                : delta * Math.Sign(g.Weight);
            return (g.Field, g.Target, Delta: delta, Gain: gain);
        }).Where(v => v.Gain >= .005).OrderByDescending(v => v.Gain / (v.Target ?? 1)).ToArray();
        if (improvements.Length == 0) return null;
        var lead = improvements[0];
        string reason = lead.Field == SwapGoal.Calories
            ? $"{DiaryTargets.Format(lead.Gain, "kcal")} closer to target"
            : $"{(lead.Delta > 0 ? "+" : "−")}{DiaryTargets.Format(Math.Abs(lead.Delta), lead.Field.Unit)} {lead.Field.Name.ToLowerInvariant()}"
                + (lead.Target.HasValue ? " · closer to target" : "");
        return pick with { Reason = reason, Score = score };
    }
}
