namespace CalorieContext.Mobile;

// A review is scoped to the selected date. Locks refer to existing draft row IDs,
// so two identical portions on the same plate can be protected independently.
internal sealed record DailyBalance(WeeklyImprovements Source, DateOnly Day, IReadOnlySet<long> Locked)
{
    internal MealPlan Plan => Source.Days.Single(d => d.Day == Day).Plan;
    internal static PlannedMeal[] InMealOrder(IReadOnlyList<DiaryEntry> draft)
    {
        var order = DiaryEntry.MealChoices(draft);
        return PlannedMeal.Groups(draft).OrderBy(m => Array.IndexOf(order, m.Meal)).ToArray();
    }

    internal WeekSuggestion[] Suggest(CancellationToken token = default)
    {
        if (Day < Source.Menu.Today) return [];
        var plan = Plan;
        var remaining = InMealOrder(plan.Draft)
            .Where(m => m.Foods.Any(f => !Locked.Contains(f.Id))).ToList();
        var onMenu = plan.ProjectedEntries().Where(f => f.HasRecipe)
            .Select(f => "r:" + f.Nutrition.Details.RecipeId).ToHashSet();
        var used = Source.Days.SelectMany(d => d.Plan.ProjectedEntries()).Where(f => f.HasRecipe)
            .Select(f => "r:" + f.Nutrition.Details.RecipeId).ToHashSet();
        var picks = new List<WeekSuggestion>();

        // Re-score the remaining meals after each improvement. Independent suggestions
        // against the starting total could each try to fill the entire same gap.
        while (remaining.Count > 0)
        {
            var current = Total(plan);
            WeekSuggestion? best = null;
            foreach (var meal in remaining)
            {
                token.ThrowIfCancellationRequested();
                var menu = Source.Menu with { Original = meal, Plan = plan };
                var next = Source.BestFor(menu, current, used, token, Locked, onMenu);
                if (next != null && (best == null || next.Score > best.Score)) best = next;
            }
            if (best == null) break;
            remaining.Remove(best.Meal);
            used.Add(best.Choice.Key);
            if (!best.IsAdjustment) onMenu.Add(best.Choice.Key);
            foreach (var food in best.Choice.Foods.Where(f => f.HasRecipe))
                onMenu.Add("r:" + food.Nutrition.Details.RecipeId);
            picks.Add(best);
            plan = plan with { Draft = plan.Draft.Where(f => f.Meal != best.Meal.Meal)
                .Concat(best.Choice.Foods).ToArray() };
        }
        return picks.ToArray();
    }

    internal BalancePreview Preview(WeekSuggestion[] selected)
    {
        var menu = Source.Menu;
        var plan = Plan;
        var slots = selected.Select(p => p.Meal.Meal).ToHashSet();
        var fixedFoods = plan.Logged.Concat(plan.Draft.Where(f => !slots.Contains(f.Meal))).ToArray();
        var after = Recipe.TotalOf(fixedFoods.Concat(selected.SelectMany(s => s.Choice.Foods)).ToArray(), f => f.Nutrition);
        var before = Total(plan);
        var metrics = Source.Fields.Select(field => new WeekAverage(field, null, field.Read(before),
            field.Read(after), WeekAverage.TargetFor(field, plan.Targets))).ToArray();

        // Check the exact combination, including when a user removes one of the picks.
        var checks = PlanReview.Create(new(selected.SelectMany(p => p.Choice.Ingredients).ToArray(),
            fixedFoods, plan.Targets), menu.Advisor, menu.Problems.Select(p => p.Key).ToHashSet(StringComparer.Ordinal));
        string? block = selected.Length == 0 ? "Choose at least one change."
            : checks.Alerts.Count != 0 ? "This combination has Health Advisor alerts. Review your choices."
            : WeeklyImprovements.MissingRequired(after, plan.Targets, menu.Advisor)
                ? "The projected day is missing nutrition needed for a target or active limit."
            : null;
        var changes = selected.Select(p => new MealSwapChange(p.Meal, p.Choice.Foods, checks)).ToArray();
        var week = MealSwapWeek.Build(menu, Source.Week, Source.Days, changes, Source.Saved,
            menu.Stock.ToDictionary(p => p.Id));
        return new(this, selected, metrics, checks, week, block);
    }

    private static Nutrition Total(MealPlan plan) => Recipe.TotalOf(plan.ProjectedEntries(), f => f.Nutrition);
}

internal sealed record BalancePreview(DailyBalance Balance, WeekSuggestion[] Selected, WeekAverage[] Metrics,
    PlanReview Checks, MealSwapWeek Week, string? Block);

internal sealed partial class DiaryStore
{
    internal bool TryBalanceDay(BalancePreview preview, DateOnly today, bool refreshList)
    {
        var balance = preview.Balance;
        if (preview.Block != null || balance.Day < today || preview.Selected.Length == 0) return false;
        var previous = balance.Source;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var fresh = ReadWeeklyImprovements(db, tx, previous.Week, today, previous.Focus, previous.Method);
        if (fresh == null || !fresh.Menu.SameSettings(previous.Menu)) return false;
        var current = balance with { Source = fresh };
        var choices = current.Suggest().ToDictionary(s => s.Meal.Meal);
        var selected = new List<WeekSuggestion>();
        foreach (var pick in preview.Selected)
        {
            if (pick.Meal.Day != balance.Day || !choices.Remove(pick.Meal.Meal, out var match) ||
                !match.Meal.Foods.SequenceEqual(pick.Meal.Foods) || !match.Choice.SameAs(pick.Choice)) return false;
            selected.Add(match);
        }
        var verified = current.Preview(selected.ToArray());
        if (verified.Block != null || !verified.Week.SameAs(preview.Week)) return false;
        return CommitMealSwaps(db, tx, [verified.Week], refreshList, "Daily balance", selected.Any(p => p.IsAdjustment));
    }
}
