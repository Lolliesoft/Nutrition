using System.Text;

namespace CalorieContext.Mobile;

internal enum ShoppingState { ToBuy, Purchased, Have }
internal enum ShoppingCategory { Produce, Meat, Dairy, Bakery, Pantry, Other }

internal sealed record ShoppingQuantity(double Amount, string Unit)
{
    internal bool IsValid => ServingMeasurements.PositiveAmount(Amount).HasValue
        && !string.IsNullOrWhiteSpace(Unit) && !Unit.Any(char.IsControl);

    internal string Display
    {
        get
        {
            string number = Amount is > 0 and < 0.01 ? $"<{NutritionFact.FormatNumber(0.01)}" : NutritionFact.FormatNumber(Amount);
            if (Unit.Equals("each", StringComparison.OrdinalIgnoreCase))
                return number;
            if (char.IsDigit(Unit[0]))
                return Amount == 1 ? Unit : $"{number} × {Unit}";
            return $"{number} {Unit}";
        }
    }
}

internal sealed record ShoppingItem(string FoodKey, string Name, double? Amount, string? Serving, string? Review,
    ShoppingState State = ShoppingState.ToBuy, ShoppingCategory? CategoryOverride = null, ShoppingQuantity? Adjustment = null)
{
    private const string ExtraPrefix = "Extra:";
    internal bool IsManual => FoodKey.StartsWith(ExtraPrefix, StringComparison.Ordinal);
    internal ShoppingCategory Category => CategoryOverride ?? SuggestCategory(Name);
    internal ShoppingQuantity? Quantity => Adjustment ?? (Amount is double amount ? new(amount, Serving ?? "g") : null);
    internal ShoppingItem PlanItem => this with { State = ShoppingState.ToBuy, CategoryOverride = null, Adjustment = null };
    internal ShoppingItem Toggled => this with { State = State == ShoppingState.ToBuy ? ShoppingState.Purchased : ShoppingState.ToBuy };
    internal (string Food, string? Unit, string? Review) Identity => (FoodKey, Serving?.ToUpperInvariant(), Review);
    internal bool IsValid => !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(FoodKey)
        && Enum.IsDefined(State) && (CategoryOverride is null || Enum.IsDefined(CategoryOverride.Value))
        && (Adjustment is null || Adjustment.IsValid)
        && (Amount.HasValue ? ServingMeasurements.PositiveAmount(Amount).HasValue && Review is null
            : !string.IsNullOrWhiteSpace(Review))
        && (Serving is null || !string.IsNullOrWhiteSpace(Serving))
        && (!IsManual || (Guid.TryParseExact(FoodKey[ExtraPrefix.Length..], "N", out _) && !Name.Any(char.IsControl)
            && Adjustment is null && Serving is not null && Quantity is { IsValid: true }));

    public bool IsChecked => State == ShoppingState.Purchased;
    public bool IsDone => State != ShoppingState.ToBuy;
    public bool NeedsReview => Review is not null && Adjustment is null;
    public string Portion => Quantity?.Display ?? $"Review · {Review}";
    public string Detail => IsManual ? $"{Portion} · Added" : Adjustment is null ? Portion : $"{Portion} · Edited";
    public string EditDescription => $"Edit {Name}";
    public string ToggleDescription => State == ShoppingState.ToBuy
        ? $"Mark {Name}, {Portion}, purchased" : $"Return {Name}, {Portion}, to the shopping list";

    internal static ShoppingItem Manual(string name, ShoppingQuantity quantity) =>
        new($"{ExtraPrefix}{Guid.NewGuid():N}", name.Trim(), quantity.Amount, quantity.Unit.Trim(), null);

    // A local suggestion only. The shopper can choose a different aisle for any item.
    internal static ShoppingCategory SuggestCategory(string name)
    {
        foreach (string word in name.ToLowerInvariant().Split([' ', ',', '.', '-', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            switch (word)
            {
                case "apple" or "apples" or "banana" or "bananas" or "orange" or "oranges" or "berries"
                    or "strawberries" or "blueberries" or "grapes" or "avocado" or "avocados" or "lemon" or "lemons"
                    or "broccoli" or "carrots" or "carrot" or "spinach" or "lettuce" or "onion" or "onions" or "garlic"
                    or "pepper" or "peppers" or "tomato" or "tomatoes" or "cucumber" or "potato" or "potatoes" or "kale":
                    return ShoppingCategory.Produce;
                case "chicken" or "beef" or "pork" or "turkey" or "lamb" or "salmon" or "fish" or "shrimp"
                    or "steak" or "bacon" or "ham" or "sausage" or "tuna":
                    return ShoppingCategory.Meat;
                case "milk" or "cheese" or "cheddar" or "cream" or "butter" or "yogurt" or "yoghurt" or "egg" or "eggs":
                    return ShoppingCategory.Dairy;
                case "bread" or "bagel" or "bagels" or "buns" or "loaf" or "tortillas" or "muffins" or "baguette":
                    return ShoppingCategory.Bakery;
                case "rice" or "oats" or "oatmeal" or "pasta" or "spaghetti" or "noodles" or "cereal" or "flour"
                    or "sugar" or "oil" or "salt" or "coffee" or "tea" or "beans" or "lentils" or "nuts" or "honey":
                    return ShoppingCategory.Pantry;
            }
        }
        return ShoppingCategory.Other;
    }
}

internal sealed class ShoppingGroup(ShoppingCategory category, IEnumerable<ShoppingItem> items) : List<ShoppingItem>(items)
{
    public string Title { get; } = category.ToString();
}

internal sealed record ShoppingList(IReadOnlyList<ShoppingItem> Items, bool PlanChanged, int PlannedItemCount)
{
    internal static ShoppingGroup[] Groups(IEnumerable<ShoppingItem> items, ShoppingState state) =>
        items.Where(item => item.State == state).GroupBy(item => item.Category).OrderBy(group => group.Key)
            .Select(group => new ShoppingGroup(group.Key, group.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)))
            .ToArray();

    internal static bool Matches(ShoppingItem item, string? query) =>
        string.IsNullOrWhiteSpace(query) || item.Name.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase)
            || item.Category.ToString().Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static string ToBuyText(IEnumerable<ShoppingItem> items, bool quantities = true, ShoppingCategory? aisle = null) =>
        string.Join("\n", Groups(items, ShoppingState.ToBuy).SelectMany(group => group)
            .Where(item => aisle is null || item.Category == aisle)
            .Select(item => OneLine(quantities && item.Quantity is { } amount ? $"{amount.Display} {item.Name}" : item.Name)));

    private static string OneLine(string text) =>
        string.Join(" ", text.Split(['\r','\n','\u0085','\u2028','\u2029'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    internal static string ShareText(MealPlanWeek week, IEnumerable<ShoppingItem> items, bool includeCompleted)
    {
        var text = new StringBuilder($"Shopping list · {week.DateRange}");
        foreach (var state in Enum.GetValues<ShoppingState>())
        {
            if (!includeCompleted && state != ShoppingState.ToBuy)
                continue;
            var groups = Groups(items, state);
            if (groups.Length == 0)
                continue;
            if (includeCompleted)
                text.AppendLine().AppendLine().Append(state switch
                {
                    ShoppingState.ToBuy => "To buy", ShoppingState.Have => "Already have", _ => "Purchased"
                }).AppendLine();
            foreach (var group in groups)
            {
                text.AppendLine().Append(group.Title);
                foreach (var item in group)
                    text.AppendLine().Append($"• {item.Name} — {item.Portion}");
            }
        }
        return text.ToString();
    }

    internal static List<ShoppingItem> Refresh(IReadOnlyList<ShoppingItem> saved, ShoppingItem[] planned)
    {
        var previous = saved.Where(item => !item.IsManual).ToDictionary(item => item.Identity);
        var result = new List<ShoppingItem>();
        foreach (var item in planned)
        {
            if (!previous.Remove(item.Identity, out var old))
            {
                result.Add(item);
                continue;
            }
            // A larger requirement reopens a purchase unless the shopper set a specific amount.
            bool needsMore = old.IsChecked && old.Adjustment is null && item.Amount > old.Amount;
            result.Add(item with
            {
                State = needsMore ? ShoppingState.ToBuy : old.State,
                CategoryOverride = old.CategoryOverride,
                Adjustment = old.Adjustment
            });
        }
        result.AddRange(saved.Where(item => item.IsManual));
        // Keep a custom shopping quantity even if its last draft was logged or removed.
        foreach (var old in previous.Values)
            if (old.Adjustment is { } quantity)
                result.Add(ShoppingItem.Manual(old.Name, quantity) with { State = old.State, CategoryOverride = old.CategoryOverride });
        return result;
    }

    internal static ShoppingItem[] Build(IReadOnlyList<DiaryEntry> drafts, IReadOnlyList<Recipe> recipes) =>
        BuildIndexed(drafts, recipes.ToDictionary(recipe => recipe.Id));

    internal static ShoppingItem[] BuildIndexed(IReadOnlyList<DiaryEntry> drafts, IReadOnlyDictionary<string, Recipe> byId)
    {
        var parts = drafts.Where(draft => !draft.HasLeftover).SelectMany(Expand).ToArray();

        // Older recipe ingredients may lack a library ID. Only match by name if it is unambiguous.
        var identified = parts.Where(item => !item.FoodKey.StartsWith("Manual:", StringComparison.Ordinal))
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(item => item.FoodKey).Distinct().Take(2).ToArray(),
                StringComparer.OrdinalIgnoreCase);
        return parts.Select(item => item.FoodKey.StartsWith("Manual:", StringComparison.Ordinal)
                && identified.TryGetValue(item.Name, out var matches) && matches.Length == 1
                    ? item with { FoodKey = matches[0] } : item)
            .GroupBy(item => item.Identity)
            .Select(Combine)
            .OrderByDescending(item => item.NeedsReview)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.FoodKey, StringComparer.Ordinal)
            .ThenBy(item => item.Serving, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        IEnumerable<ShoppingItem> Expand(DiaryEntry draft)
        {
            if (draft.Nutrition.Details.RecipeId is not string id)
            {
                yield return Food(draft.Name, draft.FoodId, draft.Nutrition.Details, draft.Grams ?? draft.Quantity,
                    draft.Grams.HasValue, draft.Serving);
                yield break;
            }

            if (!byId.TryGetValue(id, out var recipe))
            {
                yield return new($"Recipe:{id}", draft.Name, null, null, "Recipe unavailable");
                yield break;
            }
            var ratio = draft.Grams is double grams ? grams / recipe.CookedGrams : draft.Quantity / recipe.Servings;
            if (ServingMeasurements.PositiveAmount(ratio) is not double factor)
            {
                yield return new($"Recipe:{id}", draft.Name, null, null,
                    draft.Grams.HasValue && recipe.CookedGrams is null ? "Cooked weight missing" : "Recipe portion missing");
                yield break;
            }
            foreach (var ingredient in recipe.Ingredients)
                yield return ForIngredient(ingredient, factor);
        }
    }

    internal static ShoppingItem ForIngredient(RecipeIngredient ingredient, double factor) =>
        Food(ingredient.Name, ingredient.FoodId, ingredient.Nutrition.Details,
            ingredient.Amount * factor, ingredient.UsesGrams, ingredient.Serving);

    private static ShoppingItem Food(string name, int? foodId, NutritionDetails details, double? amount,
        bool byWeight, string? serving)
    {
        name = name.Trim();
        string key = FoodFavorite.ForFood(foodId, details) is FoodFavorite food
            ? $"{food.Source}:{food.Key}" : $"Manual:{name.ToUpperInvariant()}";
        // A label such as "1 cup" is descriptive. Only a saved weight can convert it to grams.
        if (!byWeight && details.ServingMeasurements is { Weight: double weight })
        {
            amount *= weight;
            byWeight = true;
        }
        if (ServingMeasurements.PositiveAmount(amount) is null || (!byWeight && string.IsNullOrWhiteSpace(serving)))
            return new(key, name, null, null, "Amount or unit missing");
        return new(key, name, amount, byWeight ? null : serving!.Trim(), null);
    }

    private static ShoppingItem Combine(IEnumerable<ShoppingItem> group)
    {
        var first = group.First();
        if (first.NeedsReview)
            return first;
        var total = ServingMeasurements.PositiveAmount(group.Sum(item => item.Amount));
        return total.HasValue ? first with { Amount = total }
            : first with { Amount = null, Review = "Check total amount" };
    }
}
