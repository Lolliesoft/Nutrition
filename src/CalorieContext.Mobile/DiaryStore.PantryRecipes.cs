using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal (IReadOnlyList<Recipe> Recipes, PantryRecipeIndex Stock, DiaryDaySummary? Plan)
        ReadPantryRecipes(DateOnly today, DateOnly? planDay = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var plan = planDay is DateOnly day ? ReadMealPlan(db, transaction, day).Project() : null;
        return (ReadRecipes(command), new PantryRecipeIndex(ReadPantry(command), PantryRecipeIndex.StockDate(today, planDay)), plan);
    }

    private static List<ShoppingItem> GroceriesForReview(SqliteCommand command, MealPlanWeek week)
    {
        var list = ReadSavedItems(command, week);
        if (list.Count == 0)
        {
            // Include drafts on first use, without creating a list if the user cancels.
            command.Parameters.Clear();
            list.AddRange(PlannedGroceries(command, week));
        }
        return list;
    }

    internal RecipeGroceries PreviewRecipeGroceries(MealPlanWeek week, PantryRecipeMatch match)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return RecipeGroceries.For(match, GroceriesForReview(command, week));
    }

    internal bool TryAddRecipeGroceries(MealPlanWeek week, PantryRecipeMatch match, RecipeGroceries preview, DateOnly today)
    {
        if (preview.Additions.Length == 0)
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        // Recompute inside the write transaction. Never add a stale shortfall or a second copy.
        var recipe = ReadRecipes(command).FirstOrDefault(recipe => recipe.Id == match.Recipe.Id);
        if (recipe is null || recipe.Name != match.Recipe.Name)
            return false;
        var current = new PantryRecipeIndex(ReadPantry(command), today).Match(recipe, match.Servings);
        if (!current.Checks.SequenceEqual(match.Checks))
            return false;
        var list = GroceriesForReview(command, week);
        var confirmed = RecipeGroceries.For(current, list);
        if (!confirmed.Additions.SequenceEqual(preview.Additions) || confirmed.AlreadyListed != preview.AlreadyListed
            || confirmed.ReviewCount != preview.ReviewCount)
            return false;
        foreach (var item in confirmed.Additions)
        {
            var extra = ShoppingItem.Manual(item.Name, item.Quantity);
            if (!extra.IsValid)
                throw new InvalidDataException("A missing ingredient contains invalid details.");
            list.Add(extra);
        }
        ReplaceShoppingItems(command, week, list);
        transaction.Commit();
        return true;
    }
}
