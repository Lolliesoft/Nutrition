namespace CalorieContext.Mobile;

// The editor owns the draft. A search captures the whole batch including the position
// of the ingredient, since two rows can have identical names, weights and nutrition.
internal sealed record RecipeSwapBatch(RecipeIngredient[] Ingredients, int Index, double Servings, string? RecipeId)
{
    internal bool IsWeekPreview { get; init; }
    internal SwapTarget Target(DateOnly today) =>
        new(new ScanPortion(Ingredients[Index]).Entry(today, "1 serving"), EntryDestination.Diary) { Batch = this };

    internal bool CanReplace(IList<RecipeIngredient> current, double servings) =>
        Servings == servings && Ingredients.SequenceEqual(current);

    internal DiaryEntry[] Others(DateOnly day) => Ingredients.Where((_, i) => i != Index)
        .Select(i => new ScanPortion(i).Entry(day, "1 serving")).ToArray();

    internal static PlanReview Review(IEnumerable<DiaryEntry> batch, double servings, string? recipeId,
        HealthAdvisorSettings advisor, IReadOnlySet<string> marked, IReadOnlySet<string> markedNames)
    {
        var one = batch.Select(food => food with { Nutrition = food.Nutrition.Scale(1 / servings) }).ToArray();
        var review = PlanReview.Create(new(one, [], default), advisor, marked);
        var extra = new List<string>();
        if (recipeId != null && marked.Contains(ProblemFood.RecipeKey(recipeId)))
            extra.Add("The original recipe is marked as a Problem Food.");
        foreach (var food in one)
            if (markedNames.Contains(food.Name.Trim()) && !(ProblemFood.KeyFor(food) is string key && marked.Contains(key)))
                extra.Add($"{food.Name} matches the name of a Problem Food.");
        if (advisor.Labels.Enabled && one.Any(f => NutritionDetails.NormalizeIngredients(f.Nutrition.Details.Ingredients) == null))
            extra.Add("Some ingredient lists are unavailable. Check the packages against your label checks.");
        return extra.Count == 0 ? review : new([..extra, ..review.Alerts], review.Details);
    }
}

// Match only compatible quantities. Stock is a hint, never a reservation or deduction.
internal sealed class RecipeSwapStock(IReadOnlyList<PantryItem> stock, DateOnly today)
{
    internal IngredientCheck? For(DiaryEntry replacement, IEnumerable<DiaryEntry> remaining)
    {
        string? code = replacement.Nutrition.Details.ProductSource?.Barcode;
        string name = replacement.Name.Trim();
        bool Matches(string otherName, string? otherCode) => code != null && otherCode != null
            ? code == otherCode : name.Equals(otherName.Trim(), StringComparison.OrdinalIgnoreCase);
        var candidates = stock.Where(item => item.Amount > 0 && !(item.BestBefore < today)
            && Matches(item.Name, item.Barcode)).Select(item => item with { Name = name }).ToArray();
        if (candidates.Length == 0) return null;

        ShoppingItem Needed(DiaryEntry entry)
        {
            var item = ShoppingList.ForIngredient(ScanPortion.Ingredient(entry), 1) with { Name = name };
            if (!entry.Grams.HasValue && entry.Quantity * entry.Nutrition.Details.ProductSource?.MillilitresPerServing is > 0 and double ml)
                item = item with { Amount = ml, Serving = "mL" };
            return item;
        }

        var needs = remaining.Where(e => Matches(e.Name, e.Nutrition.Details.ProductSource?.Barcode))
            .Prepend(replacement).Select(Needed);
        var checks = new PantryRecipeIndex(candidates, today).CheckItems(needs);
        // Don't claim full coverage when repeated rows cannot share a unit.
        return checks.Length == 1 && checks[0].Available > 0 ? checks[0] : null;
    }
}

internal sealed partial class DiaryStore
{
    internal RecipeIngredient? ReviewRecipeReplacement(SwapContext reviewed, ScanPortion portion)
    {
        if (reviewed.Target.Batch == null || ReadSwap(reviewed.Target) is not { } current || !reviewed.SameAs(current))
            return null;
        var entry = portion.Entry(current.Original.Day, current.Original.Meal);
        var ingredient = ScanPortion.Ingredient(entry);
        return ingredient.IsValid && current.Eligible(entry) ? ingredient : null;
    }

    internal PlanReview ReviewRecipe(Recipe recipe, string? originalId)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var problems = ReadProblemFoods(command);
        return RecipeSwapBatch.Review(recipe.Ingredients.Select(i => new ScanPortion(i).Entry(default, "1 serving")),
            recipe.Servings, originalId, ReadHealthAdvisorSettings(db, tx),
            problems.Select(p => p.Key).ToHashSet(StringComparer.Ordinal),
            problems.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }
}
