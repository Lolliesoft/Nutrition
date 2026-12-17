namespace CalorieContext.Mobile;

internal sealed record IntakePattern(string Name, bool Above, int Count, int Compared, string Summary,
    string? Example, DateOnly[] Dates)
{
    public string Title => $"{Name} · {(Above ? "above" : "below")} on {Count} of {Compared} days";
    public bool HasExample => Example != null;
    public string OpenDate => $"Review {Dates.Length} matching days  ›";
}

internal sealed record NutritionInsights(DateOnly Start, DateOnly End, int Logged, int Eligible, IntakePattern[] Patterns)
{
    internal static NutritionInsights Create(DateOnly end, int period, IReadOnlyList<DiaryEntry> entries,
        Func<DateOnly, DayPlan> plans, HealthAdvisorSettings advisor, IReadOnlySet<string> marked, IReadOnlyList<Recipe> recipes)
    {
        var start = NutrientTrendReport.FirstDay(end, period);
        var days = entries.Where(e => e.Day >= start && e.Day <= end).GroupBy(e => e.Day).OrderBy(g => g.Key)
            .Select(g => (Date: g.Key, Foods: g.ToArray(), Targets: plans(g.Key).Targets)).ToArray();
        var patterns = new List<IntakePattern>();
        var limits = NutrientGoal.ForAdvisor(advisor).Where(g => g.Reference is > 0).ToArray();
        int eligible = 0;
        Compare("Calories", "kcal", n => n.Calories, t => t.Calories);
        if (!advisor.Kidney.Enabled)
            Compare("Protein", "g", n => n.Protein, t => t.Protein);
        Compare("Carbs", "g", n => n.Carbs, t => t.Carbs);
        Compare("Fat", "g", n => n.Fat, t => t.Fat);
        foreach (var limit in limits)
            Compare(limit.Nutrient.DisplayName, limit.Nutrient.Unit, limit.Nutrient.Read, _ => limit.Reference, true);
        return new(start, end, days.Length, eligible, patterns.OrderByDescending(p => p.Count).ToArray());

        void Compare(string name, string unit, Func<Nutrition, double?> read, Func<DiaryTargets, double?> target, bool upper = false)
        {
            var complete = days.Select(day => (day.Date, day.Foods, Total: LoggedNutrient.ForDay(day.Foods, read),
                    Target: target(day.Targets)))
                .Where(d => d.Target is > 0 && d.Total.IsComplete && d.Total.Subtotal.HasValue).ToArray();
            if (complete.Length < 2) return;
            eligible++;
            foreach (bool above in new[] { true, false })
            {
                if (upper && !above) continue;
                var matched = complete.Where(d => (d.Total.KnownTotal - d.Target!.Value) * (above ? 1 : -1)
                    > d.Target.Value * 1e-12).ToArray();
                if (matched.Length < 2 || matched.Length * 2 < complete.Length) continue;
                double gap = matched.Average(d => Math.Abs(d.Total.KnownTotal - d.Target!.Value));
                string Format(double value) => DiaryTargets.Format(value, unit);
                string detail = $"On those days you logged {Format(matched.Average(d => d.Total.KnownTotal))} a day on average, "
                    + $"{Format(gap)} {(above ? "above" : "below")} your {(upper ? "limit" : "target")}.";
                string? example = null;
                if (above)
                {
                    var top = matched.SelectMany(m => m.Foods).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(g => (Name: g.Key, Sum: g.Sum(e => read(e.Nutrition) ?? 0))).MaxBy(p => p.Sum);
                    example = $"Largest contributor across those days · {top.Name} ({Format(top.Sum)} total)";
                }
                else if (!advisor.Kidney.Enabled && !advisor.Labels.Enabled && !advisor.Care.Safety.Enabled
                    && advisor.Care.Conditions == CareCondition.None)
                {
                    var option = Options().Select(food => (Food: food, Amount: read(food.Nutrition)))
                        .Where(x => x.Amount is > 0 && x.Amount <= gap &&
                            limits.All(l => l.Nutrient.Read(x.Food.Nutrition) <= l.Reference) &&
                            (!advisor.MealCarbs.Enabled || advisor.MealCarbs.Target == null ||
                                x.Food.Nutrition.Carbs <= advisor.MealCarbs.Target))
                        .OrderByDescending(x => x.Amount).FirstOrDefault();
                    if (option.Food is { } item)
                        example = $"From your foods · {item.Name} ({item.PortionDescription}) contains {Format(option.Amount!.Value)}.";
                }
                patterns.Add(new(name, above, matched.Length, complete.Length, detail, example, matched.Select(m => m.Date).ToArray()));
            }
        }

        IEnumerable<DiaryEntry> Options()
        {
            foreach (var food in days.SelectMany(d => d.Foods))
                if (food.HasPortion && food.Nutrition.Details.RecipeId == null &&
                    ProblemFood.KeyFor(food) is string key && !marked.Contains(key)) yield return food;
            foreach (var recipe in recipes)
                if (!marked.Contains(ProblemFood.RecipeKey(recipe.Id)) &&
                    !recipe.IngredientEntries(end, "Lunch", 1).Any(i => ProblemFood.KeyFor(i) is string key && marked.Contains(key))
                    && recipe.ForPlannedMeal(end, "Lunch", recipe.BatchNutrition, 1) is { } serving)
                    yield return serving;
        }
    }
}

internal sealed partial class DiaryStore
{
    internal NutritionInsights ReadNutritionInsights(DateOnly end, int period)
    {
        if (period is not (NutrientTrendReport.ShortPeriod or NutrientTrendReport.LongPeriod))
            throw new ArgumentOutOfRangeException(nameof(period));
        var first = NutrientTrendReport.FirstDay(end, period);
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        return NutritionInsights.Create(end, period, ReadDiaryRange(db, tx, first, end), PlansFor(db, tx, first, end),
            ReadHealthAdvisorSettings(db, tx), ReadProblemFoods(cmd).Select(p => p.Key).ToHashSet(StringComparer.Ordinal), ReadRecipes(cmd));
    }
}
