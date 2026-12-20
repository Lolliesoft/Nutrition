using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record MealChoice(string Meal, Recipe Recipe, double Servings)
{
    // A one-off ingredient swap is saved as individual food portions. The original
    // recipe and all earlier diary snapshots keep their own quantities and identity.
    internal RecipeIngredient[]? Changes { get; init; }
    internal Recipe Effective => Changes == null ? Recipe : Recipe with { Ingredients = Changes, CookedGrams = null };
    internal DiaryEntry Entry(DateOnly day) => Effective.ForPlannedMeal(day, Meal, Effective.BatchNutrition, Servings)
        ?? throw new InvalidDataException("This portion cannot be calculated.");
    internal DiaryEntry[] Draft(DateOnly day) => Changes == null ? [Entry(day)] : Effective.IngredientEntries(day, Meal, Servings);
}

internal sealed record SmartPreview(DiaryEntry[] Additions, DiaryDaySummary Totals, IngredientCheck[] Supplies,
    PlanReview Advisor);

internal sealed record SmartMealPlan(DateOnly Day, MealPlan Existing, IReadOnlyList<Recipe> Recipes,
    PantryRecipeIndex Stock, HealthAdvisorSettings Advisor, IReadOnlySet<string> Marked)
{
    internal PlanningHints? Hints { get; init; }
    private static readonly string[] Meals = ["Breakfast", "Lunch", "Dinner", "Snacks"];
    private static double Share(string meal) => meal switch { "Breakfast" => 25, "Lunch" => 30, "Dinner" => 35, _ => 10 };
    internal string[] OpenMeals => Meals.Where(meal => !Existing.ProjectedEntries().Any(e =>
        meal.Equals(e.Meal, StringComparison.OrdinalIgnoreCase) ||
        meal == "Snacks" && e.Meal.EndsWith(" snack", StringComparison.OrdinalIgnoreCase))).ToArray();

    // A preview always starts with the existing date. Never reserve food or create a diary entry here.
    internal SmartPreview Preview(IReadOnlyList<MealChoice> choices)
    {
        if (choices.Select(c => c.Meal).Distinct().Count() != choices.Count ||
            choices.Any(c => !OpenMeals.Contains(c.Meal) || !Recipes.Contains(c.Recipe) ||
                !double.IsFinite(c.Servings) || c.Servings is < 0.25 or > 10))
            throw new InvalidDataException("Check the selected meals and quantities.");
        if (choices.Any(c => c.Changes != null && (c.Changes.Length != c.Recipe.Ingredients.Count || !c.Effective.IsValid)))
            throw new InvalidDataException("Check the swapped ingredients.");
        var entries = choices.SelectMany(c => c.Draft(Day)).ToArray();
        var draft = Existing.Draft.Concat(entries).ToArray();
        var totals = (Existing with { Draft = draft }).Project();
        var supplies = Stock.CheckItems(ShoppingList.Build(draft, Recipes));
        var ingredients = choices.SelectMany(c => c.Effective.IngredientEntries(Day, c.Meal, c.Servings)).ToArray();
        var review = PlanReview.Create(new(ingredients, Existing.ProjectedEntries(), Existing.Targets), Advisor, Marked);
        var problems = choices.Where(c => Marked.Contains(ProblemFood.RecipeKey(c.Recipe.Id)))
            .Select(c => $"{c.Meal} · {c.Recipe.Name} — marked as a problem food");
        return new(entries, totals, supplies, review with { Alerts = problems.Concat(review.Alerts).ToArray() });
    }

    internal MealChoice[] Suggest(IReadOnlyDictionary<string, int>? uses = null,
        IReadOnlySet<string>? skipped = null, IReadOnlyDictionary<string, string>? previous = null)
    {
        var meals = OpenMeals.Where(m => skipped?.Contains(m) != true).ToArray();
        var choices = new List<MealChoice>();
        var projected = Existing.ProjectedEntries().ToList();
        var groceries = ShoppingList.Build(Existing.Draft, Recipes).ToList();
        var alreadyPlanned = projected.Select(e => e.Nutrition.Details.RecipeId).OfType<string>().ToHashSet();
        var menu = Recipes.Where(r => !Marked.Contains(ProblemFood.RecipeKey(r.Id)))
            .Select(r => (Recipe: r, Batch: r.BatchNutrition)).OrderBy(x => x.Recipe.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        double shares = meals.Sum(Share);
        foreach (var meal in meals)
        {
            var before = DiaryDaySummary.Totals(projected, Existing.Targets, []);
            if (PlanMetric.Balance(before.Calories) is <= 0) break;
            double fraction = Share(meal) / shares;
            shares -= Share(meal);
            MealChoice? best = null;
            double high = double.NegativeInfinity;
            var goals = Hints?.Baselines(projected) ?? [];
            foreach (var (recipe, batch) in menu)
            {
                if (alreadyPlanned.Contains(recipe.Id) || choices.Any(c => c.Recipe.Id == recipe.Id)) continue;
                bool category = meal.Equals(recipe.Info.Category, StringComparison.OrdinalIgnoreCase);
                double preference = (category ? 3 : Meals.Contains(recipe.Info.Category) ? -2 : 0)
                    + (recipe.Info.Favorite ? 0.75 : 0);
                preference += Hints?.PreferenceScore(recipe, meal) ?? 0;
                if (uses != null)
                {
                    preference -= Math.Min(5, uses.GetValueOrDefault(recipe.Id) * 1.25);
                    if (previous?.GetValueOrDefault(meal) == recipe.Id) preference -= 3;
                }
                foreach (var amount in Portions(before, batch, recipe.Servings, fraction))
                {
                    var entry = recipe.ForPlannedMeal(Day, meal, batch, amount);
                    if (entry is null) continue;
                    var after = PlanMetric.Calories.After(before, entry.Nutrition);
                    if (PlanMetric.Balance(after) is < 0 || before.Calories.HasTarget && entry.Nutrition.Calories is null)
                        continue;
                    double score = preference - Math.Abs(amount - 1) * 0.1;
                    foreach (var metric in PlanMetric.All)
                    {
                        if (PlanMetric.Balance(metric.Read(before)) is not double left ||
                            metric.Portion(entry.Nutrition) is not double value) continue;
                        double goal = Math.Max(0, left) * fraction;
                        double fit = 1 - Math.Min(2, Math.Abs(goal - value) / Math.Max(1, goal));
                        score += (Hints?.Weight(metric) ?? (metric == PlanMetric.Calories ? 5 : 1)) * fit;
                    }
                    score += PlanningHints.NutrientScore(goals, entry.Nutrition);
                    if (!Stock.Empty)
                    {
                        var required = recipe.Ingredients.Select(i => ShoppingList.ForIngredient(i, amount / recipe.Servings));
                        var check = Stock.CheckItems(groceries.Concat(required));
                        if (check.Length > 0)
                        {
                            score += 2.0 * check.Count(c => c.Ready) / check.Length;
                            if (uses != null && check.Any(c => c.UseSoon.HasValue && c.Ready &&
                                recipe.Ingredients.Any(i => i.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase))))
                                score += 1.5;
                        }
                    }
                    if (score <= high) continue;
                    var ingredients = recipe.IngredientEntries(Day, meal, amount);
                    if (PlanReview.Create(new(ingredients, projected, Existing.Targets), Advisor, Marked).Alerts.Count != 0)
                        continue;
                    best = new(meal, recipe, amount);
                    high = score;
                }
            }
            if (best is null) continue;
            choices.Add(best);
            projected.Add(best.Entry(Day));
            groceries.AddRange(best.Recipe.Ingredients.Select(i =>
                ShoppingList.ForIngredient(i, best.Servings / best.Recipe.Servings)));
        }
        return choices.ToArray();
    }

    // Snap to quarter servings, keeping automatic suggestions within half to two servings.
    private static IEnumerable<double> Portions(DiaryDaySummary before, Nutrition batch, double yield, double fraction)
    {
        if (PlanMetric.Balance(before.Calories) is not double kcal || batch.Calories is not > 0) return [1];
        var nearest = Math.Clamp(Math.Round(kcal * fraction / batch.Calories.Value * yield * 4) / 4, 0.5, 2);
        return new[] { nearest, 1, 0.5, Math.Max(0.5, nearest - 0.25) }.Distinct();
    }
}

internal sealed partial class DiaryStore
{
    internal SmartMealPlan ReadSmartPlan(DateOnly day, DateOnly today)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadSmartPlan(db, tx, day, today);
    }

    private static SmartMealPlan ReadSmartPlan(SqliteConnection db, SqliteTransaction tx, DateOnly day, DateOnly today)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        return new(day, ReadMealPlan(db, tx, day), ReadRecipes(command),
            new(ReadPantry(command), PantryRecipeIndex.StockDate(today, day)), ReadHealthAdvisorSettings(db, tx),
            ReadProblemFoods(command).Select(p => p.Key).ToHashSet(StringComparer.Ordinal));
    }

    internal bool TrySaveSmartPlan(SmartMealPlan source, MealChoice[] choices, DateOnly today)
    {
        if (choices.Length == 0) return false;
        var reviewed = source.Preview(choices);
        using var db = Open();
        using var tx = db.BeginTransaction();
        var current = ReadSmartPlan(db, tx, source.Day, today);
        if (current.Existing.Targets != source.Existing.Targets ||
            !current.Existing.Logged.SequenceEqual(source.Existing.Logged) ||
            !current.Existing.Draft.SequenceEqual(source.Existing.Draft)) return false;
        var fresh = new List<MealChoice>();
        foreach (var choice in choices)
        {
            var recipe = current.Recipes.FirstOrDefault(r => r.Id == choice.Recipe.Id);
            if (recipe is null || !recipe.Ingredients.SequenceEqual(choice.Recipe.Ingredients)) return false;
            fresh.Add(choice with { Recipe = recipe });
        }
        var verified = current.Preview(fresh);
        if (!verified.Additions.SequenceEqual(reviewed.Additions) || !verified.Supplies.SequenceEqual(reviewed.Supplies)
            || verified.Advisor.Report != reviewed.Advisor.Report) return false;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = InsertEntry(EntryDestination.Draft);
        foreach (var entry in verified.Additions) WriteEntry(command, entry);
        tx.Commit();
        return true;
    }
}
