namespace CalorieContext.Mobile;

internal sealed record PantryUse(PantryItem Before, double Remaining)
{
    internal PantryItem After => Before with { Amount = Remaining };

    private string Format(double amount) => amount == Math.Round(amount, 2)
        ? Before.Display(amount) : $"{amount:G10} {Before.Unit}";

    internal string Change => $"{Format(Before.Amount)} → {Format(Remaining)}";
    internal string Batch => Before.BestBefore is DateOnly date
        ? $"{Before.Location} · Best before {date:MMM d, yyyy}" : Before.Location.ToString();
    internal string? Warning => Remaining == 0 ? "Out of stock" : After.IsLow ? "Low stock" : null;
    internal string Description => $"{Batch}\n{Change}" + (Warning is null ? "" : $" · {Warning}");
}

internal sealed record CookingIngredient(IngredientCheck Check, PantryUse[] Uses)
{
    internal bool CanUse => Uses.Length > 0;

    internal static CookingIngredient Allocate(IngredientCheck check, PantryRecipeIndex stock)
    {
        // A flagged match has an uncertain amount, unit or date. Never guess its deduction.
        if (check.Required is not double needed || check.Review is not null || check.Available <= 0)
            return new(check, []);

        double scale = PantryInventory.Measure(check.Name, check.Unit).Scale;
        double left = Math.Min(needed, check.Available);
        var uses = new List<PantryUse>();
        foreach (var batch in stock.CookingOrder(check))
        {
            double batchScale = PantryInventory.Measure(batch.Name, batch.Unit).Scale;
            double inBatchUnits = left * (scale / batchScale);
            bool empty = IngredientCheck.Difference(batch.Amount, inBatchUnits) == 0;
            double take = empty ? batch.Amount : inBatchUnits;
            if (batch.ChangeAmount(take, add: false) is not { } after || after.Amount < 0)
                return new(check, []);
            uses.Add(new(batch, after.Amount));
            left = IngredientCheck.Difference(left, take * (batchScale / scale));
            if (left <= needed * 1e-12)
                break;
        }
        return new(check, left > needed * 1e-12 ? [] : uses.ToArray());
    }
}

internal sealed record PantryCookPreview(Recipe Recipe, double Servings, DateOnly Today, CookingIngredient[] Ingredients)
{
    internal static PantryCookPreview Create(Recipe recipe, double servings, DateOnly today, PantryRecipeIndex stock)
    {
        if (recipe.ScaleToServings(servings) is null)
            throw new ArgumentOutOfRangeException(nameof(servings));
        var match = stock.Match(recipe, servings);
        return new(recipe, servings, today, match.Checks.Select(check => CookingIngredient.Allocate(check, stock)).ToArray());
    }

    internal bool Matches(PantryCookPreview current) =>
        Today == current.Today && Servings == current.Servings && Recipe.Id == current.Recipe.Id
        && Recipe.Name == current.Recipe.Name && Recipe.Servings == current.Recipe.Servings
        && Recipe.CookedGrams == current.Recipe.CookedGrams
        && Recipe.Ingredients.SequenceEqual(current.Recipe.Ingredients)
        && Ingredients.Length == current.Ingredients.Length
        && Ingredients.Zip(current.Ingredients).All(pair => pair.First.Check == pair.Second.Check
            && pair.First.Uses.SequenceEqual(pair.Second.Uses));
}

internal sealed record PantryCookReceipt(string Id, string RecipeName, double Servings, DateOnly Day, PantryUse[] Uses)
{
    internal LeftoverBatch? Leftovers { get; init; }
    internal bool UndoBlocked => Leftovers is { PlanCount: > 0 };

    internal bool MatchesStock(IEnumerable<PantryItem> pantry)
    {
        var items = pantry.ToDictionary(item => item.Id);
        return Uses.All(use => items.GetValueOrDefault(use.Before.Id) == use.After);
    }
}
