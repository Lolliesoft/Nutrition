using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record GroceryDecision(GroceryEdit Change, int Index, GroceryLine? Current, string? Blocked, bool Conflict)
{
    internal bool Available => Blocked == null;
    internal string Description => Blocked ?? (Conflict ? "Changed on phone · keep phone or select Windows" : "Ready to review");
    internal string Preview
    {
        get
        {
            var edit = Change;
            var lines = new List<string> { $"Phone · {Current?.Need ?? "Unavailable"}" };
            if (edit.ChangesQuantity) lines.Add($"Windows · {edit.After.Need}");
            if (edit.ChangesPacks)
            {
                lines.Add($"Phone packs · {Packs(Current?.Packs)}");
                lines.Add($"Windows packs · {Packs(edit.After.Packs)}");
            }
            if (edit.Purchased) lines.Add("Windows · Mark purchased");
            return string.Join("\n", lines);
        }
    }
    private static string Packs(PackageOptions? packs)
    {
        static string Pack(GroceryPack p) => $"{p.Size:0.###} at {p.Price?.ToString("0.00") ?? "no price"}";
        return packs == null ? "None" : Pack(packs.First) + (packs.Second == null ? "" : " / " + Pack(packs.Second));
    }
}

internal sealed record GroceryReviewSnapshot(MealPlanWeek Week, GroceryChanges Reply, ShoppingItem[] Items,
    GroceryDecision[] Rows);

internal sealed partial class DiaryStore
{
    internal GroceryReviewSnapshot PreviewChanges(MealPlanWeek week, GroceryChanges reply)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReviewChanges(db, tx, week, reply);
    }

    private static GroceryReviewSnapshot ReviewChanges(SqliteConnection db, SqliteTransaction tx,
        MealPlanWeek week, GroceryChanges reply)
    {
        if (!reply.Valid) throw new InvalidDataException("Choose a Windows grocery changes file.");
        if (week.First != reply.First || week.Last != reply.Last)
            throw new InvalidDataException($"These changes belong to {new MealPlanWeek(reply.First, reply.Last).DateRange}. Open that shopping week first.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var items = ReadSavedItems(cmd, week).ToArray();
        // Match on the same grouping used by Share for Windows. Never guess a split
        // or change an already completed row, even if the list order has changed.
        var lookup = Enumerable.Range(0, items.Length).Where(i => !items[i].IsDone)
            .ToLookup(i => EstimateLine(items[i]).Key);
        var lines = GroceryStorage.Load(db, tx, GroceryLine.Group(items.Where(i => !i.IsDone).Select(EstimateLine)))
            .ToDictionary(l => l.Key);
        var rows = reply.Edits.Select(edit =>
        {
            var key = edit.Before.Key;
            if (!lines.TryGetValue(key, out var current))
                return new GroceryDecision(edit, -1, null, "Missing, already purchased or marked Have", false);
            var group = lookup[key];
            if (group.Count() != 1)
                return new GroceryDecision(edit, -1, current, "Combined items · review separately on phone", false);
            if (!current.Valid || current.Amount == null || current.Unit == "?")
                return new GroceryDecision(edit, -1, current, "Review the amount on the phone first", false);
            int index = group.First();
            if (!edit.Purchased && (!edit.ChangesQuantity || current.Amount == edit.After.Amount)
                && (!edit.ChangesPacks || current.Packs == edit.After.Packs))
                return new GroceryDecision(edit, index, current, "Already applied", false);
            bool conflict = current != edit.Before;
            return new GroceryDecision(edit, index, current, null, conflict);
        }).ToArray();
        return new(week, reply, items, rows);
    }

    internal bool ApplyGroceryChanges(GroceryReviewSnapshot reviewed, IReadOnlyList<int> selected)
    {
        if (selected.Count == 0 || selected.Distinct().Count() != selected.Count) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var fresh = ReviewChanges(db, tx, reviewed.Week, reviewed.Reply);
        if (!fresh.Items.SequenceEqual(reviewed.Items) || !fresh.Rows.SequenceEqual(reviewed.Rows)) return false;
        bool changedList = false;
        foreach (int index in selected)
        {
            if ((uint)index >= fresh.Rows.Length || !fresh.Rows[index].Available) return false;
            var row = fresh.Rows[index];
            var edit = row.Change;
            var item = fresh.Items[row.Index];
            if (edit.ChangesPacks && !GroceryStorage.Save(db, tx, row.Current!, edit.After.Packs)) return false;
            if (edit.ChangesQuantity && edit.After.Amount is decimal amount)
            {
                item = item.IsManual ? item with { Amount = (double)amount } :
                    item with { Adjustment = new((double)amount, edit.After.Unit) };
            }
            if (edit.Purchased) item = item with { State = ShoppingState.Purchased };
            if (!item.IsValid) return false;
            changedList |= item != fresh.Items[row.Index];
            fresh.Items[row.Index] = item;
        }
        if (changedList)
        {
            using var command = db.CreateCommand();
            command.Transaction = tx;
            ReplaceShoppingItems(command, reviewed.Week, fresh.Items);
        }
        tx.Commit();
        return true;
    }
}
