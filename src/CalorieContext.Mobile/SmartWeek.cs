using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record WeekSlot(DateOnly Day, string Meal, MealChoice? Pick, bool Locked = false)
{
    internal DiaryEntry? Leftover { get; init; }
}
internal sealed record WeekMenuDay(DateOnly Date, SmartPreview Preview);
internal sealed record WeekMenu(WeekMenuDay[] Days, IngredientCheck[] Supplies)
{
    internal DiaryEntry[] Additions => Days.SelectMany(d => d.Preview.Additions).ToArray();
    internal string[] Alerts => Days.SelectMany(d => d.Preview.Advisor.Alerts.Select(a => $"{d.Date:ddd d} · {a}")).ToArray();
}

internal sealed record SmartWeek(MealPlanWeek Range, DateOnly Today, SmartMealPlan[] Days, PantryItem[] Pantry)
{
    internal LeftoverBatch[] Leftovers { get; init; } = [];
    internal WeekSettings Settings => new(Days[0].Hints?.Options ?? new(),
        Days.Select(d => d.Hints?.Preference ?? new DayPreference()).ToArray());

    // Reserve only on the private preview, including locks on later dates.
    private Dictionary<string, double> Available(IEnumerable<WeekSlot> slots)
    {
        var remaining = Leftovers.ToDictionary(b => b.Id, b => b.Available);
        foreach (var slot in slots.Where(s => s.Leftover != null))
        {
            var entry = slot.Leftover!;
            var batch = Leftovers.FirstOrDefault(b => b.Id == entry.LeftoverId);
            if (batch == null || slot.Pick != null || slot.Day < Today || slot.Day < batch.Cooked || batch.BestBefore < slot.Day ||
                entry.Quantity is not > 0 || entry.Quantity > remaining[batch.Id] ||
                batch.FreePortion(entry.Quantity.Value, PortionUnit.Servings) is not { } portion ||
                batch.ForPlan(portion, slot.Day, slot.Meal) != entry)
                throw new InvalidDataException("Review available leftover servings.");
            remaining[batch.Id] = IngredientCheck.Difference(remaining[batch.Id], entry.Quantity.Value);
        }
        return remaining;
    }

    private DiaryEntry? SuggestLeftover(SmartMealPlan day, string meal, List<DiaryEntry> draft, Dictionary<string, double> free)
    {
        if (day.Day < Today || day.Advisor.Labels.Enabled || day.Advisor.Care.Safety.Enabled ||
            day.Advisor.Care.Conditions != CareCondition.None) return null;
        var prior = day.Existing.Logged.Concat(draft).ToArray();
        foreach (var batch in Leftovers)
        {
            if (day.Day < batch.Cooked || batch.BestBefore < day.Day || free[batch.Id] <= 0 ||
                prior.Any(e => e.LeftoverId == batch.Id) ||
                day.Recipes.Any(r => r.Name.Equals(batch.Name, StringComparison.OrdinalIgnoreCase)
                    && day.Marked.Contains(ProblemFood.RecipeKey(r.Id)))) continue;
            double amount = Math.Min(1, free[batch.Id]);
            if (batch.FreePortion(amount, PortionUnit.Servings) is not { } portion) continue;
            var item = batch.ForPlan(portion, day.Day, meal);
            var totals = DiaryDaySummary.Totals(prior.Append(item).ToArray(), day.Existing.Targets, []);
            if (PlanMetric.Balance(totals.Calories) is < 0 ||
                WeeklyImprovements.MissingRequired(item.Nutrition, day.Existing.Targets, day.Advisor) ||
                PlanReview.Create(new([item], prior, day.Existing.Targets), day.Advisor, day.Marked).Alerts.Count != 0) continue;
            free[batch.Id] = IngredientCheck.Difference(free[batch.Id], amount);
            return item;
        }
        return null;
    }

    // Preview cooking against a private copy, earliest usable batch first. No inventory is reserved.
    internal static void Allocate(Dictionary<string, PantryItem> stock, PantryRecipeIndex index, IngredientCheck[] needed)
    {
        foreach (var check in needed)
        {
            if (check.Required is not double amount) continue;
            double left = amount * PantryInventory.Measure(check.Name, check.Unit).Scale;
            foreach (var batch in index.CookingOrder(check))
            {
                double scale = PantryInventory.Measure(batch.Name, batch.Unit).Scale;
                double taken = Math.Min(stock[batch.Id].Amount, left / scale);
                stock[batch.Id] = batch with { Amount = stock[batch.Id].Amount - taken };
                left -= taken * scale;
                if (left <= 0) break;
            }
        }
    }

    internal WeekSlot[] Suggest(IReadOnlyList<WeekSlot>? previous = null, bool includePast = false)
    {
        var stock = Pantry.ToDictionary(p => p.Id);
        var slots = new List<WeekSlot>();
        var free = Available((previous ?? []).Where(s => s.Locked));
        var uses = Days.SelectMany(d => d.Existing.ProjectedEntries()).Select(e => e.Nutrition.Details.RecipeId)
            .OfType<string>().GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        foreach (var day in Days)
        {
            var last = previous?.Where(s => s.Day == day.Day).ToArray() ?? [];
            var locked = last.Where(s => s.Locked).ToDictionary(s => s.Meal);
            var fixedMeals = locked.Values.Select(s => s.Pick).OfType<MealChoice>().ToArray();
            foreach (var meal in fixedMeals)
                uses[meal.Recipe.Id] = uses.GetValueOrDefault(meal.Recipe.Id) + 1;
            var draft = day.Existing.Draft.Concat(fixedMeals.SelectMany(c => c.Draft(day.Day)))
                .Concat(locked.Values.Select(s => s.Leftover).OfType<DiaryEntry>()).ToList();
            if (day.Hints?.Options.Leftovers == true)
            {
                foreach (var meal in day.OpenMeals.Where(m => m is "Lunch" or "Dinner" && !locked.ContainsKey(m)))
                {
                    var item = SuggestLeftover(day, meal, draft, free);
                    if (item == null) continue;
                    locked.Add(meal, new WeekSlot(day.Day, meal, null) { Leftover = item });
                    draft.Add(item);
                }
            }
            var index = new PantryRecipeIndex(stock.Values, PantryRecipeIndex.StockDate(Today, day.Day));
            var remaining = day with { Stock = index, Existing = day.Existing with { Draft = draft } };
            var suggestions = day.Day < Today && !includePast ? [] : remaining.Suggest(uses, locked.Keys.ToHashSet(),
                last.Where(s => s.Pick != null).ToDictionary(s => s.Meal, s => s.Pick!.Recipe.Id));
            foreach (var meal in day.OpenMeals)
            {
                var slot = locked.GetValueOrDefault(meal) ?? new WeekSlot(day.Day, meal,
                    suggestions.FirstOrDefault(c => c.Meal == meal));
                slots.Add(slot);
                if (!slot.Locked && slot.Pick is { } pick) uses[pick.Recipe.Id] = uses.GetValueOrDefault(pick.Recipe.Id) + 1;
            }
            var all = draft.Concat(suggestions.Select(c => c.Entry(day.Day))).ToArray();
            Allocate(stock, index, index.CheckItems(ShoppingList.Build(all, day.Recipes)));
        }
        return slots.ToArray();
    }

    internal WeekMenu Preview(IReadOnlyList<WeekSlot> slots)
    {
        if (slots.Any(s => s.Day < Range.First || s.Day > Range.Last || s.Pick != null && s.Pick.Meal != s.Meal))
            throw new InvalidDataException("Meal does not belong to this week.");
        var stock = Pantry.ToDictionary(p => p.Id);
        if (slots.GroupBy(s => (s.Day, s.Meal)).Any(g => g.Count() > 1))
            throw new InvalidDataException("Duplicate meal in the preview.");
        Available(slots);
        var results = new List<WeekMenuDay>();
        var checks = new List<IngredientCheck>();
        foreach (var day in Days)
        {
            var selected = slots.Where(s => s.Day == day.Day).Select(s => s.Pick).OfType<MealChoice>().ToArray();
            var index = new PantryRecipeIndex(stock.Values, PantryRecipeIndex.StockDate(Today, day.Day));
            var extras = slots.Where(s => s.Day == day.Day).Select(s => s.Leftover).OfType<DiaryEntry>().ToArray();
            if (extras.Any(e => !day.OpenMeals.Contains(e.Meal))) throw new InvalidDataException("Meal is occupied.");
            var existing = day.Existing with { Draft = day.Existing.Draft.Concat(extras).ToArray() };
            var preview = (day with { Stock = index, Existing = existing }).Preview(selected);
            if (extras.Length > 0)
            {
                var ingredients = selected.SelectMany(p => p.Effective.IngredientEntries(day.Day, p.Meal, p.Servings));
                var review = PlanReview.Create(new(extras.Concat(ingredients).ToArray(), day.Existing.ProjectedEntries(),
                    day.Existing.Targets), day.Advisor, day.Marked);
                preview = preview with { Additions = [..extras, ..preview.Additions], Advisor = review with
                    { Alerts = preview.Advisor.Alerts.Union(review.Alerts).ToArray() } };
            }
            Allocate(stock, index, preview.Supplies);
            results.Add(new(day.Day, preview));
            checks.AddRange(preview.Supplies);
        }
        return new(results.ToArray(), CombineSupplies(checks));
    }

    // Accumulate the shortfall by compatible unit. A batch can cover at most one day's allocation.
    internal static IngredientCheck[] CombineSupplies(IEnumerable<IngredientCheck> checks) =>
        checks.GroupBy(c => PantryInventory.Measure(c.Name, c.Unit).Key).Select(group =>
        {
            var first = group.First();
            var factor = PantryInventory.Measure(first.Name, first.Unit).Scale;
            double InUnits(IngredientCheck c, double n) => n * PantryInventory.Measure(c.Name, c.Unit).Scale / factor;
            return first with
            {
                Required = group.All(c => c.Required.HasValue) ? group.Sum(c => InUnits(c, c.Required!.Value)) : null,
                Available = group.Sum(c => InUnits(c, Math.Min(c.Available, c.Required ?? 0))),
                Review = group.FirstOrDefault(c => c.Review != null)?.Review
            };
        }).OrderBy(c => c.Ready).ThenBy(c => c.Name).ToArray();
}

internal sealed partial class DiaryStore
{
    internal SmartWeek ReadSmartWeek(MealPlanWeek week, DateOnly today)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadSmartWeek(db, tx, week, today);
    }

    private static SmartWeek ReadSmartWeek(SqliteConnection db, SqliteTransaction tx, MealPlanWeek week, DateOnly today)
    {
        int length = week.Last.DayNumber - week.First.DayNumber + 1;
        if (length is < 1 or > 7) throw new ArgumentOutOfRangeException(nameof(week));
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var recipes = ReadRecipes(cmd);
        var pantry = ReadPantry(cmd).ToArray();
        var advisor = ReadHealthAdvisorSettings(db, tx);
        var marked = ReadProblemFoods(cmd).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var options = ReadWeekSettings(cmd, week);
        var hints = ReadPlanningHints(cmd, options, week, today);
        var batches = ReadLeftovers(cmd).Where(b => b.Available > 0).ToArray();
        var days = Enumerable.Range(0, length).Select(week.First.AddDays).Select((day, index) =>
            new SmartMealPlan(day, ReadMealPlan(db, tx, day), recipes,
                new(pantry, PantryRecipeIndex.StockDate(today, day)), advisor, marked) { Hints = hints[index] }).ToArray();
        return new(week, today, days, pantry) { Leftovers = batches };
    }

    internal bool TrySaveSmartWeek(SmartWeek source, WeekSlot[] slots, DateOnly today)
    {
        if (source.Today != today) return false;
        var before = source.Preview(slots);
        if (before.Additions.Length == 0) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var current = ReadSmartWeek(db, tx, source.Range, today);
        if (!source.Settings.Matches(current.Settings) ||
            !source.Days[0].Hints!.Goals.SequenceEqual(current.Days[0].Hints!.Goals) ||
            slots.Where(s => s.Leftover != null).Any(s => !current.Leftovers.Any(b =>
                b.Id == s.Leftover!.LeftoverId && source.Leftovers.Contains(b)))) return false;
        foreach (var (prior, fresh) in source.Days.Zip(current.Days))
            if (prior.Existing.Targets != fresh.Existing.Targets ||
                !prior.Existing.Draft.SequenceEqual(fresh.Existing.Draft) ||
                !prior.Existing.Logged.SequenceEqual(fresh.Existing.Logged)) return false;
        var recipes = current.Days[0].Recipes.ToDictionary(r => r.Id);
        var verified = slots.Where(s => s.Leftover != null).ToList();
        foreach (var slot in slots.Where(s => s.Pick != null))
        {
            var pick = slot.Pick!;
            if (!recipes.TryGetValue(pick.Recipe.Id, out var fresh) || fresh.Servings != pick.Recipe.Servings ||
                !fresh.Ingredients.SequenceEqual(pick.Recipe.Ingredients)) return false;
            verified.Add(slot with { Pick = pick with { Recipe = fresh } });
        }
        var check = current.Preview(verified);
        if (!before.Additions.SequenceEqual(check.Additions) || !before.Supplies.SequenceEqual(check.Supplies) ||
            before.Days.Zip(check.Days).Any(p => p.First.Preview.Advisor.Report != p.Second.Preview.Advisor.Report ||
                !p.First.Preview.Supplies.SequenceEqual(p.Second.Preview.Supplies))) return false;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        foreach (var entry in check.Additions) InsertDraft(cmd, entry);
        tx.Commit();
        return true;
    }
}
