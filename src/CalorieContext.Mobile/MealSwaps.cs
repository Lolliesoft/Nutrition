namespace CalorieContext.Mobile;

internal sealed record PlannedMeal(DateOnly Day, string Meal, DiaryEntry[] Foods)
{
    internal static PlannedMeal[] Groups(IEnumerable<DiaryEntry> drafts) =>
        drafts.GroupBy(f => (f.Day, f.Meal)).Where(g => !g.Any(f => f.HasLeftover))
            .Select(g => new PlannedMeal(g.Key.Day, g.Key.Meal, g.ToArray())).ToArray();

    // Compare a multiset of full portions. The same recipes planned in a different order
    // qualify, but an extra side dish, edited label or different serving does not.
    internal bool SamePortions(IEnumerable<DiaryEntry> other)
    {
        static DiaryEntry Portion(DiaryEntry entry) => entry with { Id = 0, Day = default };
        var counts = Foods.GroupBy(Portion).ToDictionary(group => group.Key, group => group.Count());
        int seen = 0;
        foreach (var food in other)
        {
            var key = Portion(food);
            if (!counts.TryGetValue(key, out int count) || count == 0) return false;
            counts[key] = count - 1;
            seen++;
        }
        return seen == Foods.Length;
    }

    public string Heading => $"{Day:ddd, MMM d} · {Meal}";
    public string Summary => string.Join(" · ", Foods.Select(f => f.Name));
    internal Nutrition Total => Recipe.TotalOf(Foods, f => f.Nutrition);
    internal string Description => $"{Heading} · {Nutrition.FormatCalories(Total.Calories)}";
}

internal sealed record MealAlternative(string Key, string Name, string Portion, DiaryEntry[] Foods,
    DiaryEntry[] Ingredients, double Gain, string Difference, int Covered, int Needed, string? Notice)
{
    public string Title => Name;
    public string Source => Portion;
    public string Impact => Difference;
    public bool Ready => Needed > 0 && Covered == Needed;
    public string Supply => Ready ? "In pantry" : $"{Covered} of {Needed} on hand";
    public string? Warning => Notice;
    public bool HasNotice => Notice != null;
    internal bool SameAs(MealAlternative other) => Key == other.Key && Name == other.Name
        && Foods.SequenceEqual(other.Foods) && Ingredients.SequenceEqual(other.Ingredients);
}

internal sealed record MealSwapMenu(PlannedMeal Original, DateOnly Today, MealPlan Plan, PlannedMeal[] Repeats,
    IReadOnlyDictionary<string, Recipe> Recipes, (long Id, string Name, DiaryEntry[] Foods)[] Saved,
    PantryItem[] Stock, HealthAdvisorSettings Advisor, ProblemFood[] Problems, DiaryNutrient[] Tracked, int Generation)
{
    private readonly HashSet<string> marked = Problems.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
    private readonly HashSet<string> blockedNames = Problems.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    internal bool SameSettings(MealSwapMenu other) => Today == other.Today && Generation == other.Generation &&
        Advisor == other.Advisor && Problems.SequenceEqual(other.Problems) &&
        Tracked.SequenceEqual(other.Tracked) && Stock.SequenceEqual(other.Stock);
    internal double InitialServings => Original.Foods is [{ HasRecipe: true, Quantity: > 0 and <= 10 } food]
        ? food.Quantity.Value : 1;

    internal MealAlternative[] Rank(SwapGoal goal, double servings, CancellationToken token = default,
        bool excludeAlerts = false)
    {
        if (servings is <= 0 or > 10 || !double.IsFinite(servings)) return [];
        var day = Original.Day;
        string meal = Original.Meal;
        var current = Original.Total;
        var stock = new PantryRecipeIndex(Stock, PantryRecipeIndex.StockDate(Today, day));
        var options = new List<MealAlternative>();
        foreach (var recipe in Recipes.Values)
        {
            token.ThrowIfCancellationRequested();
            if (recipe.ForPlannedMeal(day, meal, recipe.BatchNutrition, servings) is { } entry)
                Add("r:" + recipe.Id, recipe.Name, $"Recipe · {Recipe.DescribeServings(servings)}", [entry]);
        }
        foreach (var saved in Saved)
        {
            token.ThrowIfCancellationRequested();
            Add("m:" + saved.Id, saved.Name, saved.Foods.Length == 1 ? "Saved meal · 1 food"
                : $"Saved meal · {saved.Foods.Length} foods",
                saved.Foods.Select(f => f with { Day = day, Meal = meal }).ToArray());
        }
        return options.OrderBy(o => o.HasNotice).ThenByDescending(o => o.Ready).ThenByDescending(o => o.Gain)
            .ThenByDescending(o => o.Covered / (double)Math.Max(o.Needed, 1))
            .ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        void Add(string key, string name, string basis, DiaryEntry[] foods)
        {
            if (foods.Length == 0 || Original.SamePortions(foods)) return;
            var total = Recipe.TotalOf(foods, f => f.Nutrition);
            if (goal.Improvement(current, total) is not double gain || goal.Field != null && gain < 0.005) return;
            var parts = IngredientsFor(foods, key.StartsWith("m:", StringComparison.Ordinal));
            if (parts == null) return;
            var supplies = stock.CheckItems(ShoppingList.BuildIndexed(foods, Recipes));
            var review = Check(Plan, parts, day);
            if (excludeAlerts && review.Alerts.Count != 0) return;
            string? note = review.Alerts.Count > 0 ? $"Health Advisor · {review.Alerts.Count} to review"
                : MissingLabels(parts) ? "Incomplete ingredients · check labels" : null;
            options.Add(new(key, name, basis, foods, parts, gain, goal.Difference(current, total),
                supplies.Count(s => s.Ready), supplies.Length, note));
        }
    }

    internal DiaryEntry[]? IngredientsFor(DiaryEntry[] foods, bool verifySnapshot)
    {
        var parts = new List<DiaryEntry>();
        foreach (var entry in foods)
        {
            if (Blocked(entry)) return null;
            if (entry.Nutrition.Details.RecipeId is not string id)
            {
                parts.Add(entry);
                continue;
            }
            // Saved portions can reference an older recipe. Never use today's ingredients
            // as the basis of a different historical nutrition snapshot.
            if (!Recipes.TryGetValue(id, out var recipe)) return null;
            double? count = entry.Grams is double grams ? grams / recipe.GramsPerServing : entry.Quantity;
            if (count is not > 0 || !double.IsFinite(count.Value)) return null;
            if (verifySnapshot && recipe.ForDiary(entry.Day, entry.Meal, recipe.BatchNutrition, entry.Grams ?? count.Value,
                entry.Grams != null ? PortionUnit.Grams : PortionUnit.Servings).Nutrition != entry.Nutrition) return null;
            parts.AddRange(recipe.IngredientEntries(entry.Day, entry.Meal, count.Value));
        }
        if (parts.Any(Blocked) || Advisor.Labels.Enabled && parts.Any(f =>
            PackageLabelReview.Create(Advisor.Labels, f.Nutrition.Details).Checks.Any(c => c.IsAlert))) return null;
        return parts.ToArray();
    }

    private bool Blocked(DiaryEntry entry) => entry.HasLeftover || string.IsNullOrWhiteSpace(entry.Name)
        || entry.Nutrition.Details.ProductSource is { Discontinued: true } || blockedNames.Contains(entry.Name.Trim())
        || ProblemFood.KeyFor(entry) is string key && marked.Contains(key);

    internal bool MissingLabels(IEnumerable<DiaryEntry> foods) => Advisor.Labels.Enabled &&
        foods.Any(f => NutritionDetails.NormalizeIngredients(f.Nutrition.Details.Ingredients) == null);

    internal PlanReview Check(MealPlan existing, IEnumerable<DiaryEntry> ingredients, DateOnly day)
    {
        var rest = existing.Logged.Concat(existing.Draft.Where(f => f.Meal != Original.Meal)).ToArray();
        return PlanReview.Create(new(ingredients.Select(f => f with { Day = day }).ToArray(), rest,
            existing.Targets), Advisor, marked);
    }
}

internal enum MealSwapScope { Meal, Day, Week }

internal sealed record MealSwapChange(PlannedMeal Before, DiaryEntry[] After, PlanReview Advisor)
{
    internal DiaryEntry[] ReplaceIn(MealPlan day) =>
        day.Draft.Where(f => f.Meal != Before.Meal).Concat(After).ToArray();

    internal static IReadOnlyList<DiaryEntry> ApplyTo(MealPlanWeekDay day, IEnumerable<MealSwapChange> changes)
    {
        var replacements = changes.Where(c => c.Before.Day == day.Day).ToDictionary(c => c.Before.Meal);
        return replacements.Count == 0 ? day.Draft :
            day.Draft.Where(f => !replacements.ContainsKey(f.Meal)).Concat(replacements.Values.SelectMany(c => c.After)).ToArray();
    }
}

internal sealed record MealSwapWeek(MealPlanWeek Week, MealPlanWeekDay[] Days, MealSwapChange[] Changes,
    ShoppingItem[] Saved, ShoppingItem[] Updated, IngredientCheck[] Supplies)
{
    internal bool SameAs(MealSwapWeek other) =>
        Week == other.Week && Saved.SequenceEqual(other.Saved) && Days.Length == other.Days.Length &&
        Days.Zip(other.Days).All(pair => pair.First.Day == pair.Second.Day &&
            pair.First.Plan.Targets == pair.Second.Plan.Targets &&
            pair.First.Draft.SequenceEqual(pair.Second.Draft) &&
            pair.First.Plan.Logged.SequenceEqual(pair.Second.Plan.Logged)) &&
        Supplies.SequenceEqual(other.Supplies) && Changes.Select(c => c.Advisor.Report)
            .SequenceEqual(other.Changes.Select(c => c.Advisor.Report)) &&
        // ShoppingList.Refresh can convert orphaned custom quantities into new manual rows.
        Updated.Select(Content).SequenceEqual(other.Updated.Select(Content));

    private static ShoppingItem Content(ShoppingItem item) => item.IsManual ? item with { FoodKey = "" } : item;

    internal static MealSwapWeek Build(MealSwapMenu menu, MealAlternative choice, MealPlanWeek week,
        MealPlanWeekDay[] days, PlannedMeal[] selected, ShoppingItem[] saved, Dictionary<string, PantryItem> stock)
    {
        var changes = selected.Select(before =>
        {
            var plan = days.Single(d => d.Day == before.Day).Plan;
            var after = choice.Foods.Select(f => f with { Day = before.Day }).ToArray();
            return new MealSwapChange(before, after, menu.Check(plan, choice.Ingredients, before.Day));
        }).ToArray();
        return Build(menu, week, days, changes, saved, stock);
    }

    internal static MealSwapWeek Build(MealSwapMenu menu, MealPlanWeek week, MealPlanWeekDay[] days,
        MealSwapChange[] changes, ShoppingItem[] saved, Dictionary<string, PantryItem> stock)
    {
        var drafts = new List<DiaryEntry>();
        var checks = new List<IngredientCheck>();
        foreach (var day in days)
        {
            var next = MealSwapChange.ApplyTo(day, changes);
            drafts.AddRange(next);
            // Share one private stock balance between all the days under review.
            var index = new PantryRecipeIndex(stock.Values, PantryRecipeIndex.StockDate(menu.Today, day.Day));
            var needs = index.CheckItems(ShoppingList.BuildIndexed(next, menu.Recipes));
            SmartWeek.Allocate(stock, index, needs);
            checks.AddRange(needs);
        }
        var planned = ShoppingList.BuildIndexed(drafts, menu.Recipes);
        return new(week, days, changes, saved, ShoppingList.Refresh(saved, planned).ToArray(),
            SmartWeek.CombineSupplies(checks));
    }

    internal string ShoppingChanges(IReadOnlyDictionary<string, Recipe> recipes)
    {
        // An unopened list has no rows yet. Compare it to what opening it would show today.
        var previous = Saved.Length > 0 ? Saved : ShoppingList.BuildIndexed(Days.SelectMany(d => d.Draft).ToArray(), recipes);
        var prior = previous.ToDictionary(item => item.Identity);
        var lines = new List<string>();
        foreach (var item in Updated)
        {
            if (prior.Remove(item.Identity, out var old))
            {
                if (old != item) lines.Add($"{item.Name} · {Describe(old)} → {Describe(item)}");
            }
            else lines.Add($"+ {item.Name} · {Describe(item)}");
        }
        lines.AddRange(prior.Values.Select(item => $"− {item.Name} · {Describe(item)}"));
        return lines.Count == 0 ? "No changes to the list." : string.Join("\n", lines);

        static string Describe(ShoppingItem item) => item.Detail + (item.State switch
        {
            ShoppingState.Purchased => " · Purchased", ShoppingState.Have => " · Have", _ => ""
        });
    }
}

internal sealed record MealSwapPreview(MealSwapMenu Menu, MealAlternative Choice, SwapGoal Goal, double Servings,
    MealSwapWeek[] Weeks)
{
    internal MealSwapChange[] Changes => Weeks.SelectMany(w => w.Changes).ToArray();

    internal SwapLine[] Compare(MealSwapScope scope, DateOnly date)
    {
        var week = Weeks.Single(w => date >= w.Week.First && date <= w.Week.Last);
        var change = week.Changes.Single(c => c.Before.Day == date);
        var days = week.Days.Where(d => scope == MealSwapScope.Week || d.Day == date);
        var before = scope == MealSwapScope.Meal ? change.Before.Foods
            : days.SelectMany(day => day.Plan.ProjectedEntries()).ToArray();
        var after = scope == MealSwapScope.Meal ? change.After : days.SelectMany(day =>
        {
            var replacement = week.Changes.SingleOrDefault(c => c.Before.Day == day.Day);
            return replacement == null ? day.Plan.ProjectedEntries() :
                day.Plan.Logged.Concat(replacement.ReplaceIn(day.Plan));
        }).ToArray();
        return SwapLine.Fields(Menu.Tracked, Menu.Advisor).Select(n => new SwapLine(n.Name, n.Unit,
            LoggedNutrient.ForDay(before, n.Read), LoggedNutrient.ForDay(after, n.Read))).ToArray();
    }
}
