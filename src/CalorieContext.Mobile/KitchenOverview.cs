using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// A read-only look at the same week that the shopping list would open.
// Viewing recipes must not create a list, accept a changed plan or reset purchases.
internal sealed record KitchenOverview(MealPlanWeek Week, IReadOnlyList<PantryItem> Pantry,
    IReadOnlyList<ShoppingItem> Groceries, bool PlanChanged, DateOnly Today)
{
    internal int Low => Pantry.Count(i => i.IsLow);
    internal int Dates => Pantry.Count(i => i.IsDated(Today));
    internal int ToBuy => Groceries.Count(i => i.State == ShoppingState.ToBuy);
    internal string StockLabel => Pantry.Count == 0 ? "Add stock" : Low > 0 && Dates > 0 ? $"{Low} low · {Dates} dated"
        : Low > 0 ? $"{Low} low" : Dates > 0 ? $"{Dates} dated" : $"{Pantry.Count} in stock";
    internal string ShoppingLabel => PlanChanged ? $"{ToBuy} to buy · Review" : Groceries.Count == 0
        ? "Add groceries" : ToBuy == 0 ? "All set" : $"{ToBuy} to buy";

    internal IEnumerable<RefillLine> Refills()
    {
        var listed = Groceries.ToLookup(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        // One row per product and compatible unit. Count other locations before deciding what to buy.
        foreach (var group in Pantry.GroupBy(p => PantryInventory.Measure(p.Name, p.Unit).Key)
            .OrderBy(g => g.Key.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (group.FirstOrDefault(p => p.IsLow) is not { } low) continue;
            double scale = PantryInventory.Measure(low.Name, low.Unit).Scale;
            double total = group.Sum(p => p.Amount * (PantryInventory.Measure(p.Name, p.Unit).Scale / scale));
            var states = listed[low.Name.Trim()].Select(i => i.State).Distinct().ToArray();
            yield return new(low, total, group.Count(), states);
        }
    }
}

internal sealed record RefillLine(PantryItem Item, double Total, int Batches, ShoppingState[] States)
{
    internal string? OnList => States.Length == 0 ? null : string.Join(" · ", States.Select(state =>
        state switch { ShoppingState.ToBuy => "To buy", ShoppingState.Purchased => "Purchased", _ => "Have" }));
    internal string Detail => Batches == 1 ? $"{Item.Location} · {Item.Display(Item.Amount)} left"
        : $"{(double.IsFinite(Total) ? Item.Display(Total) : "Check amounts")} across {Batches} batches";
}

internal sealed partial class DiaryStore
{
    internal KitchenOverview ReadKitchenOverview(DateOnly day, DateOnly today)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadKitchenOverview(db, tx, MealPlanWeek.Containing(day), today);
    }

    private static KitchenOverview ReadKitchenOverview(SqliteConnection db, SqliteTransaction tx, MealPlanWeek week, DateOnly today)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var pantry = ReadPantry(command);
        var planned = PlannedGroceries(command, week);
        command.Parameters.Clear();
        var saved = ReadSavedItems(command, week);
        bool changed = saved.Count != 0 && !saved.Where(i => !i.IsManual).Select(i => i.PlanItem).SequenceEqual(planned);
        return new(week, pantry, saved.Count == 0 ? planned : saved, changed, today);
    }

    internal bool TryRestock(KitchenOverview reviewed, IReadOnlyDictionary<string, double> purchase)
    {
        if (purchase.Count == 0) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var current = ReadKitchenOverview(db, tx, reviewed.Week, reviewed.Today);
        if (!current.Pantry.SequenceEqual(reviewed.Pantry) || !current.Groceries.SequenceEqual(reviewed.Groceries)
            || current.PlanChanged != reviewed.PlanChanged) return false;

        var additions = new List<ShoppingItem>();
        foreach (var line in current.Refills())
        {
            if (!purchase.TryGetValue(line.Item.Id, out var amount)) continue;
            var addition = ShoppingItem.Manual(line.Item.Name, new(amount, line.Item.Unit));
            if (line.OnList != null || !addition.IsValid) return false;
            additions.Add(addition);
        }
        if (additions.Count != purchase.Count) return false;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        ReplaceShoppingItems(command, reviewed.Week, [.. current.Groceries, .. additions]);
        tx.Commit();
        return true;
    }
}
