using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record GrocerySuggestion(string Name, string Unit, double OnHand, double Buy, ShoppingItem? Planned)
{
    public bool Covered => Planned != null && Buy == 0;
    public string Heading => Planned == null ? "Restock" : Covered ? "Already have" : "Buy the difference";
    public string Detail => (Planned == null ? "Low stock" : $"Plan · {Planned.Portion}") +
        $"  ·  On hand {NutritionFact.FormatNumber(OnHand)} {Unit}";
    public string UnitText => Unit;
    public string Aisle => (Planned?.Category ?? ShoppingItem.SuggestCategory(Name)).ToString();
}

internal sealed record GroceryReview(MealPlanWeek Week, DateOnly Today, IReadOnlyList<PantryItem> Stock,
    IReadOnlyList<ShoppingItem> Items)
{
    internal GrocerySuggestion[] Suggestions()
    {
        var result = new List<GrocerySuggestion>();
        // Never subtract the same stock from two rows. Keep different dimensions separate.
        var named = Items.ToLookup(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        foreach (var batches in Stock.Where(p => p.BestBefore == null || p.BestBefore >= Today)
                     .GroupBy(p => PantryInventory.Measure(p.Name, p.Unit).Key))
        {
            var first = batches.First();
            double available = batches.Sum(p => p.Amount * PantryInventory.Measure(p.Name, p.Unit).Scale);
            if (!double.IsFinite(available)) continue;
            var matching = named[first.Name.Trim()].Where(i => i.Quantity is { } q &&
                PantryInventory.Measure(i.Name, q.Unit).Key == batches.Key).ToArray();
            if (matching.Length == 0)
            {
                if (named[first.Name.Trim()].Any(i => i.Quantity == null)) continue;
                double threshold = batches.Max(p => (p.LowAt ?? 0) * PantryInventory.Measure(p.Name, p.Unit).Scale);
                if (available > threshold || !double.IsFinite(threshold)) continue;
                double scale = PantryInventory.Measure(first.Name, first.Unit).Scale;
                double buy = threshold == 0 ? 1 : (2 * threshold - available) / scale;
                if (ServingMeasurements.PositiveAmount(buy) != null)
                    result.Add(new(first.Name, first.Unit, available / scale, buy, null));
                continue;
            }
            if (matching.Length != 1 || matching[0] is not { IsManual: false, IsDone: false, Adjustment: null, Quantity: { } quantity } row
                || available == 0) continue;
            double onHand = available / PantryInventory.Measure(row.Name, quantity.Unit).Scale;
            double missing = quantity.Amount - onHand;
            if (missing <= quantity.Amount * 1e-12) missing = 0;
            if (double.IsFinite(onHand) && (missing == 0 || ServingMeasurements.PositiveAmount(missing) != null))
                result.Add(new(row.Name, quantity.Unit, onHand, missing, row));
        }
        return result.OrderBy(r => r.Aisle).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}

internal sealed partial class DiaryStore
{
    internal bool TryApplyGroceries(GroceryReview review, IReadOnlyDictionary<GrocerySuggestion, double> selected)
    {
        if (selected.Count == 0) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (!ReadPantry(cmd).SequenceEqual(review.Stock)) return false;
        var items = ReadSavedItems(cmd, review.Week);
        if (!items.SequenceEqual(review.Items)) return false;
        var choices = review.Suggestions().ToHashSet();
        foreach (var (choice, buy) in selected)
        {
            if (!choices.Contains(choice) || (choice.Covered ? buy != 0 : ServingMeasurements.PositiveAmount(buy) == null))
                return false;
            if (choice.Planned is { } existing)
            {
                int index = items.IndexOf(existing);
                if (index < 0) return false;
                items[index] = choice.Covered ? existing with { State = ShoppingState.Have }
                    : existing with { Adjustment = new(buy, choice.Unit) };
            }
            else items.Add(ShoppingItem.Manual(choice.Name, new(buy, choice.Unit)));
        }
        ReplaceShoppingItems(cmd, review.Week, items);
        tx.Commit();
        return true;
    }
}
