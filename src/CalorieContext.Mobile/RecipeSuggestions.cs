namespace CalorieContext.Mobile;

internal sealed record RecipeSuggestion(Recipe Recipe, bool Review, double Score, string Reason, string Explanation)
{
    // Only the proposed ingredients get food-specific checks. Include saved meals
    // and pending plans once in the totals without ever recording the proposal.
    internal static RecipeSuggestion[] Rank(IEnumerable<Recipe> recipes, DateOnly day, string meal,
        MealPlan plan, PantryRecipeIndex stock, HealthAdvisorSettings settings, IReadOnlySet<string> marked)
    {
        var dayTotals = plan.Project();
        var existing = plan.ProjectedEntries();
        return recipes.Select(Assess).OrderBy(s => s.Review).ThenByDescending(s => s.Score)
            .ThenBy(s => s.Recipe.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        RecipeSuggestion Assess(Recipe recipe)
        {
            var candidate = recipe.Ingredients.Select(i => new DiaryEntry(0, day, meal, i.Name,
                i.UsesGrams ? i.Amount / recipe.Servings : null, i.FoodId, i.Nutrition.Scale(1 / recipe.Servings))).ToArray();
            var review = PlanReview.Create(new MealPlan(candidate, existing, plan.Targets), settings, marked);
            bool problem = marked.Contains(ProblemFood.RecipeKey(recipe.Id));
            bool alert = problem || review.Alerts.Count != 0;
            var match = stock.Match(recipe, 1, dayTotals);
            var preview = match.Preview!;
            double score = stock.Empty ? 0 : 3 * match.Coverage;
            // Favor known amounts that fit the remaining budget. No target
            // or incomplete data contributes no points for that metric.
            foreach (var metric in PlanMetric.All)
            {
                var after = metric.After(dayTotals, preview.Portion);
                if (PlanMetric.Balance(after) is not double remaining) continue;
                double weight = metric == PlanMetric.Calories ? 3 : 1;
                double gap = Math.Abs(remaining) / after.Target!.Value;
                score += weight * (remaining < 0 ? -Math.Min(1, gap) : 1 - Math.Min(1, gap) / 2);
            }
            var calorieText = PlanMetric.Calories.BalanceText(PlanMetric.Calories.After(dayTotals, preview.Portion));
            string pantry = stock.Empty ? "No pantry stock" : match.Ready ? "On hand" : match.Count;
            string reason = alert ? $"Review first · {pantry}" :
                $"{pantry} · {(preview.FitsCalories ? "Fits calories" : calorieText ?? "View details")}";
            string projected = string.Join("\n", preview.Impact().Select(m => $"{m.Name}   {m.Amount} · {m.Balance}"));
            string supplies = stock.Empty ? pantry :
                string.Join("\n", match.Checks.Select(c => $"{c.Name} · {c.Detail}"));
            string advisor = problem ? "Recipe marked as a problem food\n" : "";
            advisor += review.Report.Length == 0 ? "No applicable checks to show." : review.Report;
            return new(recipe, alert, score, reason,
                $"{day:MMM d} · {meal} · 1 serving\n\nLogged + planned + this serving\n{projected}" +
                $"\n\nPantry for one serving\n{supplies}\n\nHealth Advisor\n{advisor}" +
                "\n\nCheck ingredient labels. Missing details can limit these comparisons.");
        }
    }
}

internal sealed partial class DiaryStore
{
    internal RecipeSuggestion[] ReadRecipeSuggestions(DateOnly today, DateOnly day, string meal)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var plan = ReadMealPlan(db, transaction, day);
        var settings = ReadHealthAdvisorSettings(db, transaction);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var marked = ReadProblemFoods(command).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var stock = new PantryRecipeIndex(ReadPantry(command), PantryRecipeIndex.StockDate(today, day));
        var recipes = ReadRecipes(command);
        transaction.Commit();
        return RecipeSuggestion.Rank(recipes, day, meal, plan, stock, settings, marked);
    }
}
