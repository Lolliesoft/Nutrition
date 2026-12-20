using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record FoodSwapUndo(DiaryEntry Before, DiaryEntry After, EntryDestination Destination,
    ScanPortion? PreviousPortion = null, int Index = -1, string? ListToken = null)
{
    internal bool Matches(ScanMeal list) => ListToken != null && list.Token == ListToken
        && list.Destination == Destination && Index >= 0 && Index < list.Items.Count
        && list.Items[Index].Entry(list.Day, list.Meal) == After;
    internal bool Matches(EntryDestination destination, IEnumerable<DiaryEntry> items) =>
        ListToken == null && Destination == destination && items.Any(i => (i with { IsProblemFood = false }) == After);
}

internal sealed partial class DiaryStore
{
    // A short-lived action on this device. Backups contain the resulting food, never an undo command.
    private FoodSwapUndo? lastSwap;
    private int swapGeneration;
    internal FoodSwapUndo? LastSwap => Volatile.Read(ref lastSwap);
    internal void DismissSwap(FoodSwapUndo undo) => Interlocked.CompareExchange(ref lastSwap, null, undo);

    internal SwapContext? ReadSwap(SwapTarget target)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadSwap(db, tx, target);
    }

    private SwapContext? ReadSwap(SqliteConnection db, SqliteTransaction tx, SwapTarget target)
    {
        var original = target.Original with { IsProblemFood = false };
        if (original.HasLeftover || !Enum.IsDefined(target.Destination)) return null;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        if (target.Batch is { } batch)
        {
            if (target.Builder != null || target.Planning || batch.Index < 0 || batch.Index >= batch.Ingredients.Length
                || !(batch.Servings > 0 && double.IsFinite(batch.Servings) && double.IsFinite(1 / batch.Servings))
                || batch.Target(original.Day).Original != original) return null;
            return new(target, batch.Others(original.Day), default, ReadHealthAdvisorSettings(db, tx),
                ReadDiaryNutrients(db, tx).ToArray(), ReadProblemFoods(command).ToArray(), Volatile.Read(ref swapGeneration))
            {
                Stock = new RecipeSwapStock(ReadPantry(command), original.Day)
            };
        }
        var plan = ReadMealPlan(db, tx, original.Day);
        var rest = new List<DiaryEntry>();
        if (target.Builder is { } list)
        {
            if (target.Token == null || target.Token != list.Token || list.Destination != target.Destination
                || !MatchesQueue(command, list.Destination, target.Token)) return null;
            var pending = list.Entries();
            if (target.Index < 0 || target.Index >= pending.Length || pending[target.Index] != original) return null;
            rest.AddRange(pending.Where((_, i) => i != target.Index));
            rest.AddRange(target.Planning ? plan.ProjectedEntries() : plan.Logged);
        }
        else
        {
            // Diary and draft IDs come from different tables and may overlap.
            var rows = target.Planning ? plan.Draft : plan.Logged;
            if (!rows.Contains(original)) return null;
            rest.AddRange(rows.Where(row => row.Id != original.Id));
            if (target.Planning) rest.AddRange(plan.Logged);
        }
        command.Parameters.Clear();
        return new(target with { Original = original }, rest.ToArray(), plan.Targets,
            ReadHealthAdvisorSettings(db, tx), ReadDiaryNutrients(db, tx).ToArray(),
            ReadProblemFoods(command).ToArray(), Volatile.Read(ref swapGeneration))
        {
            Goals = new ReportStorage(db).ReadGoals(tx)
        };
    }

    internal bool TrySwapFood(SwapContext reviewed, ScanPortion portion)
    {
        if (reviewed.Target.Batch != null) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var target = reviewed.Target;
        var before = target.Original;
        var fresh = ReadSwap(db, tx, target);
        if (fresh == null || !reviewed.SameAs(fresh)) return false;
        var after = portion.Entry(before.Day, before.Meal) with { Id = before.Id };
        if (!fresh.Eligible(after) || portion.Food is { IsValid: false }
            || ServingMeasurements.PositiveAmount(portion.Amount) == null) return false;

        if (target.Builder is { } list)
        {
            var old = list.Items[target.Index];
            ReplaceBuilderItem(db, tx, list, target.Index, portion);
            Volatile.Write(ref lastSwap, new(before, after, target.Destination, old, target.Index, list.Token));
        }
        else
        {
            Save(db, tx, after, target.Destination);
            tx.Commit();
            Volatile.Write(ref lastSwap, new(before, after, target.Destination));
        }
        Volatile.Write(ref lastMealSwap, null);
        return true;
    }

    internal bool TryUndoSwap(FoodSwapUndo undo, ScanMeal? builder = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (!ReferenceEquals(LastSwap, undo)) return false;
        if (undo.PreviousPortion is { } previous)
        {
            if (builder == null || !undo.Matches(builder)) return false;
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            if (!MatchesQueue(cmd, undo.Destination, undo.ListToken)) return false;
            ReplaceBuilderItem(db, tx, builder, undo.Index, previous);
        }
        else
        {
            if (builder != null || !ReadDay(db, undo.After.Day, tx, undo.Destination).Contains(undo.After)) return false;
            Save(db, tx, undo.Before, undo.Destination);
            tx.Commit();
        }
        DismissSwap(undo);
        return true;
    }

    private static void ReplaceBuilderItem(SqliteConnection db, SqliteTransaction tx, ScanMeal list,
        int index, ScanPortion item)
    {
        var items = list.Items.ToArray();
        items[index] = item;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var token = WriteScans(command, list, items);
        tx.Commit();
        ApplyScans(list, items, token);
    }
}
