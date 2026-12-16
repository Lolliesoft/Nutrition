namespace CalorieContext.Mobile;

// A match describes one possible meal. It never reserves or consumes a batch.
internal sealed record IngredientCheck(string Name, string Unit, double? Required, double Available,
    string? Review, DateOnly? UseSoon)
{
    // Conversions and repeated fractional servings can leave a small rounding residue.
    internal static double Difference(double needed, double have) =>
        needed - have <= needed * 1e-12 ? 0 : needed - have;

    internal double Missing => Required is double amount ? Difference(amount, Available) : 0;
    public bool Ready => Review is null && Missing == 0;
    public string Amounts => Required is double amount
        ? $"Need {new ShoppingQuantity(amount, Unit).Display}  ·  Have {new ShoppingQuantity(Available, Unit).Display}"
        : "Amount unavailable";
    public string Detail => Review ?? (Ready ? "On hand" : $"Short {new ShoppingQuantity(Missing, Unit).Display}");
    public string? DateNote => UseSoon is DateOnly date ? $"Best before {date:MMM d, yyyy}" : null;
    public bool HasDate => UseSoon.HasValue;
}

internal sealed record PantryRecipeMatch(Recipe Recipe, double Servings, IngredientCheck[] Checks)
{
    internal RecipePlanPreview? Preview { get; init; }
    public bool HasPreview => Preview is not null;
    public string? PortionNutrition => Preview?.Description;
    internal int Covered { get; } = Checks.Count(item => item.Ready);
    internal int ToReview { get; } = Checks.Count(item => item.Review is not null);
    internal int Short => Checks.Length - Covered - ToReview;
    internal DateOnly? Earliest { get; } = Checks.Min(item => item.UseSoon);
    public bool Ready => Covered == Checks.Length;
    public bool OneShort => Short == 1 && ToReview == 0;
    public double Coverage => (double)Covered / Checks.Length;
    public string Count => $"{Covered} of {Checks.Length} on hand";
    public string Status => Ready ? "Ready" : ToReview > 0 ? "Check" : $"{Short} short";
    public string Portions => Recipe.DescribeServings(Servings);
    public string Hint
    {
        get
        {
            var first = Checks.FirstOrDefault(item => item.Review is not null) ?? Checks.FirstOrDefault(item => !item.Ready);
            if (first is not null)
                return $"{first.Name} · {first.Detail}";
            return Earliest is DateOnly date
                ? $"Use soon · {Checks.First(item => item.UseSoon == date).Name}" : "All ingredients on hand";
        }
    }
}

internal sealed class PantryRecipeIndex
{
    private readonly DateOnly today;
    private readonly ILookup<string, PantryItem> stock;

    internal PantryRecipeIndex(IEnumerable<PantryItem> batches, DateOnly today)
    {
        this.today = today;
        stock = batches.Where(item => item.Amount > 0)
            .ToLookup(item => item.Name.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    internal bool Empty => stock.Count == 0;

    internal static DateOnly StockDate(DateOnly today, DateOnly? planDay) =>
        planDay is DateOnly selected && selected > today ? selected : today;

    internal IEnumerable<PantryItem> CookingOrder(IngredientCheck check)
    {
        var key = PantryInventory.Measure(check.Name, check.Unit).Key;
        return stock[check.Name].Where(batch => !(batch.BestBefore < today)
                && PantryInventory.Measure(batch.Name, batch.Unit).Key == key)
            .OrderBy(batch => batch.BestBefore is null)
            .ThenBy(batch => batch.BestBefore)
            .ThenBy(batch => batch.Location)
            .ThenBy(batch => batch.Id, StringComparer.Ordinal);
    }

    internal PantryRecipeMatch[] Rank(IEnumerable<Recipe> recipes, bool fullBatch, DiaryDaySummary? plan = null) =>
        recipes.Select(recipe => Match(recipe, fullBatch ? recipe.Servings : 1, plan))
            .OrderByDescending(match => match.Ready)
            .ThenByDescending(match => match.OneShort)
            .ThenByDescending(match => match.Coverage)
            .ThenBy(match => match.Checks.Length - match.Covered)
            .ThenBy(match => match.Earliest ?? DateOnly.MaxValue)
            .ThenBy(match => match.Recipe.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    internal PantryRecipeMatch Match(Recipe recipe, double servings, DiaryDaySummary? plan = null)
    {
        if (ServingMeasurements.PositiveAmount(servings) is null)
            throw new ArgumentOutOfRangeException(nameof(servings));

        // Pantry rows carry names, not food IDs. Combine repeated ingredients before
        // comparison so the same 100 g cannot cover two separate 75 g ingredients.
        double factor = servings / recipe.Servings;
        var checks = CheckItems(recipe.Ingredients.Select(ingredient => ShoppingList.ForIngredient(ingredient, factor)));
        return new(recipe, servings, checks)
        {
            Preview = plan is null ? null : new RecipePlanPreview(plan,
                recipe.ForPortion(recipe.BatchNutrition, servings, PortionUnit.Servings))
        };
    }

    // Aggregate across dishes before comparing with a single supply of each ingredient.
    internal IngredientCheck[] CheckItems(IEnumerable<ShoppingItem> items) =>
        items
            .GroupBy(item => PantryInventory.Measure(item.Name, item.Quantity?.Unit ?? "").Key)
            .Select(group => Check(group.First(), group))
            .OrderBy(item => item.Ready)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    private IngredientCheck Check(ShoppingItem first, IEnumerable<ShoppingItem> group)
    {
        string name = first.Name;
        if (first.Quantity is not { } quantity)
            return new(name, "", null, 0, "Check amount", null);
        string unit = quantity.Unit;
        var (key, scale) = PantryInventory.Measure(name, unit);
        double needed = group.Sum(item => item.Quantity!.Amount * (PantryInventory.Measure(name, item.Quantity.Unit).Scale / scale));
        if (ServingMeasurements.PositiveAmount(needed) is null)
            return new(name, unit, null, 0, "Check amount", null);

        double available = 0;
        bool otherUnit = false, pastDate = false;
        DateOnly? soon = null;
        foreach (var batch in stock[name])
        {
            var measure = PantryInventory.Measure(name, batch.Unit);
            if (measure.Key != key)
                otherUnit = true;
            else if (batch.BestBefore < today)
                pastDate = true;
            else
            {
                available += batch.Amount * (measure.Scale / scale);
                if (batch.IsDated(today) && (soon is null || batch.BestBefore < soon))
                    soon = batch.BestBefore;
            }
        }
        if (!double.IsFinite(available))
            return new(name, unit, needed, 0, "Check pantry amount", null);
        string? review = null;
        if (IngredientCheck.Difference(needed, available) > 0)
        {
            if (pastDate)
                review = "Check date · earlier dates excluded";
            else if (otherUnit)
                review = "Check units · other units excluded";
        }
        return new(name, unit, needed, available, review, soon);
    }
}

internal sealed record RecipePurchase(string Name, ShoppingQuantity Quantity)
{
    public override string ToString() => $"{Name} · {Quantity.Display}";
}

internal sealed record RecipeGroceries(RecipePurchase[] Additions, int AlreadyListed, int ReviewCount)
{
    internal static RecipeGroceries For(PantryRecipeMatch match, IEnumerable<ShoppingItem> items)
    {
        var pending = items.Where(item => item.State == ShoppingState.ToBuy)
            .ToLookup(item => item.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        var additions = new List<RecipePurchase>();
        int covered = 0, review = match.ToReview;
        foreach (var check in match.Checks.Where(item => item.Review is null && !item.Ready))
        {
            var (key, scale) = PantryInventory.Measure(check.Name, check.Unit);
            double ordered = 0;
            bool uncertain = false;
            foreach (var row in pending[check.Name])
            {
                if (row.Quantity is not { } quantity)
                {
                    uncertain = true;
                    continue;
                }
                var measure = PantryInventory.Measure(row.Name, quantity.Unit);
                if (measure.Key == key)
                    ordered += quantity.Amount * (measure.Scale / scale);
                else
                    uncertain = true;
            }
            double remaining = IngredientCheck.Difference(check.Missing, ordered);
            if (!double.IsFinite(ordered) || remaining > 0 && uncertain)
                review++;
            else if (remaining == 0)
                covered++;
            else
                additions.Add(new(check.Name, new(remaining, check.Unit)));
        }
        return new(additions.ToArray(), covered, review);
    }
}
