using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record WeekSlot(DateOnly Day, string Meal, MealChoice? Pick, bool Locked = false);
internal sealed record WeekMenuDay(DateOnly Date, SmartPreview Preview);
internal sealed record WeekMenu(WeekMenuDay[] Days, IngredientCheck[] Supplies)
{
    internal DiaryEntry[] Additions => Days.SelectMany(d => d.Preview.Additions).ToArray();
    internal string[] Alerts => Days.SelectMany(d => d.Preview.Advisor.Alerts.Select(a => $"{d.Date:ddd d} · {a}")).ToArray();
}

internal sealed record SmartWeek(MealPlanWeek Range, DateOnly Today, SmartMealPlan[] Days, PantryItem[] Pantry)
{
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
        var uses = Days.SelectMany(d => d.Existing.ProjectedEntries()).Select(e => e.Nutrition.Details.RecipeId)
            .OfType<string>().GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        foreach (var day in Days)
        {
            var last = previous?.Where(s => s.Day == day.Day).ToArray() ?? [];
            var locked = last.Where(s => s.Locked).ToDictionary(s => s.Meal);
            var fixedMeals = locked.Values.Select(s => s.Pick).OfType<MealChoice>().ToArray();
            foreach (var meal in fixedMeals)
                uses[meal.Recipe.Id] = uses.GetValueOrDefault(meal.Recipe.Id) + 1;
            var draft = day.Existing.Draft.Concat(fixedMeals.Select(c => c.Entry(day.Day))).ToArray();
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
        var results = new List<WeekMenuDay>();
        var checks = new List<IngredientCheck>();
        foreach (var day in Days)
        {
            var selected = slots.Where(s => s.Day == day.Day).Select(s => s.Pick).OfType<MealChoice>().ToArray();
            var index = new PantryRecipeIndex(stock.Values, PantryRecipeIndex.StockDate(Today, day.Day));
            var preview = (day with { Stock = index }).Preview(selected);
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
        var days = Enumerable.Range(0, length).Select(week.First.AddDays).Select(day =>
            new SmartMealPlan(day, ReadMealPlan(db, tx, day), recipes,
                new(pantry, PantryRecipeIndex.StockDate(today, day)), advisor, marked)).ToArray();
        return new(week, today, days, pantry);
    }

    internal bool TrySaveSmartWeek(SmartWeek source, WeekSlot[] slots, DateOnly today)
    {
        if (source.Today != today) return false;
        var before = source.Preview(slots);
        if (before.Additions.Length == 0) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var current = ReadSmartWeek(db, tx, source.Range, today);
        foreach (var (prior, fresh) in source.Days.Zip(current.Days))
            if (prior.Existing.Targets != fresh.Existing.Targets ||
                !prior.Existing.Draft.SequenceEqual(fresh.Existing.Draft) ||
                !prior.Existing.Logged.SequenceEqual(fresh.Existing.Logged)) return false;
        var recipes = current.Days[0].Recipes.ToDictionary(r => r.Id);
        var verified = new List<WeekSlot>();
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
        cmd.CommandText = InsertEntry(EntryDestination.Draft);
        foreach (var entry in check.Additions) WriteEntry(cmd, entry);
        tx.Commit();
        return true;
    }
}
