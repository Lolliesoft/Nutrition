using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal enum BatchAction { Move, Copy, Delete }
internal sealed record BatchRow(DiaryEntry Food, string Transfer, string? Origin);
internal sealed record BatchReview(BatchAction Action, BatchRow[] Rows, DateOnly Target, string? Meal,
    DiaryEntry[] Existing, bool Duplicate, PlanReview Checks, int Generation)
{
    internal string Description => $"{Rows.Length} {(Rows.Length == 1 ? "food" : "foods")}" +
        (Action == BatchAction.Delete ? $" from {Rows[0].Food.Day:MMM d}" : $" to {Meal} · {Target:MMM d, yyyy}");
}
internal sealed record BatchReceipt(BatchReview Review, BatchRow[] After);

internal sealed partial class DiaryStore
{
    private static BatchRow[] BatchRows(SqliteTransaction tx, DateOnly day)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT {DiaryTransferColumns} FROM entries WHERE day=$day ORDER BY id;";
        cmd.Parameters.AddWithValue("$day", DayKey(day));
        using var rows = cmd.ExecuteReader();
        var result = new List<BatchRow>();
        while (rows.Read())
            result.Add(new(ReadEntry(rows), rows.GetString(13), rows.IsDBNull(14) ? null : rows.GetString(14)));
        return result.ToArray();
    }

    internal BatchReview? ReviewBatch(DiaryEntry[] selected, BatchAction action, DateOnly day, string? meal)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReviewBatch(tx, selected, action, day, meal);
    }

    private BatchReview? ReviewBatch(SqliteTransaction tx, DiaryEntry[] selected, BatchAction action, DateOnly day, string? meal)
    {
        if (!Enum.IsDefined(action) || selected.Length == 0 || selected.Any(f => f.Day != selected[0].Day || f.HasLeftover) ||
            action != BatchAction.Delete && string.IsNullOrWhiteSpace(meal)) return null;
        var ids = selected.Select(f => f.Id).ToHashSet();
        var source = BatchRows(tx, selected[0].Day).Where(x => ids.Contains(x.Food.Id)).ToArray();
        if (!source.Select(x => x.Food).SequenceEqual(selected.OrderBy(x => x.Id))) return null;
        int generation = Volatile.Read(ref swapGeneration);
        if (action == BatchAction.Delete)
            return new(action, source, selected[0].Day, null, [], false, new([], []), generation);

        // Moving within a date must not count the source again in the projection.
        if (action == BatchAction.Move && selected.Any(f => f.Day == day && f.Meal == meal))
            throw new InvalidDataException("Deselect foods already in the destination meal, or choose a different destination.");
        var db = tx.Connection!;
        var plan = ReadMealPlan(db, tx, day);
        var existing = plan.Logged.Where(f => action == BatchAction.Copy || !ids.Contains(f.Id)).ToArray();
        var incoming = source.Select(row => row.Food with { Day = day, Meal = meal! }).ToArray();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var marked = ReadProblemFoods(cmd).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var checks = PlanReview.Create(new(incoming, existing, plan.Targets), ReadHealthAdvisorSettings(db, tx), marked);
        return new(action, source, day, meal, existing, HasDuplicate(incoming, existing), checks, generation);
    }

    internal BatchReceipt? ApplyBatch(BatchReview review)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var fresh = ReviewBatch(tx, review.Rows.Select(r => r.Food).ToArray(), review.Action, review.Target, review.Meal);
        if (fresh == null || fresh.Generation != review.Generation || !review.Rows.SequenceEqual(fresh.Rows) ||
            !review.Existing.SequenceEqual(fresh.Existing) || !review.Checks.Alerts.SequenceEqual(fresh.Checks.Alerts) ||
            !review.Checks.Details.SequenceEqual(fresh.Checks.Details)) return null;
        return CommitBatch(tx, review);
    }

    // Call only after checking the reviewed rows in this write transaction. The Dashboard
    // and Manage foods both need the actual transfer IDs after an insert for safe undo.
    private BatchReceipt? CommitBatch(SqliteTransaction tx, BatchReview review)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = review.Action switch
        {
            BatchAction.Copy => $"INSERT INTO entries (day,meal,{FoodColumns}) SELECT $day,$meal,{FoodColumns} FROM entries WHERE id=$id RETURNING id;",
            BatchAction.Move => "UPDATE entries SET day=$day, meal=$meal WHERE id=$id RETURNING id;",
            _ => "DELETE FROM entries WHERE id=$id RETURNING id;"
        };
        if (review.Action != BatchAction.Delete)
        {
            cmd.Parameters.AddWithValue("$day", DayKey(review.Target));
            cmd.Parameters.AddWithValue("$meal", review.Meal!);
        }
        var id = cmd.Parameters.Add("$id", SqliteType.Integer);
        var changed = new HashSet<long>();
        foreach (var source in review.Rows)
        {
            id.Value = source.Food.Id;
            if (cmd.ExecuteScalar() is not long result || !changed.Add(result)) return null;
        }
        // Read back the real transfer IDs allocated by SQLite's AFTER INSERT trigger.
        var after = BatchRows(tx, review.Target).Where(row => changed.Contains(row.Food.Id)).ToArray();
        if (after.Length != (review.Action == BatchAction.Delete ? 0 : changed.Count)) return null;
        bool sameDayMove = review.Action == BatchAction.Move && review.Rows[0].Food.Day == review.Target;
        CommitFoodLog(tx, review.Target, sameDayMove ? 0 : after.Length);
        return new(review, after);
    }

    internal bool UndoBatch(BatchReceipt receipt)
    {
        var review = receipt.Review;
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (review.Generation != Volatile.Read(ref swapGeneration) || review.Rows.Length == 0) return false;
        var current = BatchRows(tx, review.Target);
        if (review.Action != BatchAction.Delete && !receipt.After.All(current.Contains)) return false;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (review.Action == BatchAction.Delete)
        {
            // Do not reuse an ID if a transfer or restore already brought the food back.
            cmd.CommandText = $"""
                INSERT INTO entries (id, day, meal, {FoodColumns}, transfer_id, windows_origin)
                SELECT $id,$day,$meal,$name,$grams,$food,$calories,$protein,$carbs,$fat,$serving,$quantity,$details,$transfer,$origin
                WHERE NOT EXISTS(SELECT 1 FROM entries WHERE id=$id OR transfer_id=$transfer OR windows_origin=$origin);
                """;
            foreach (var row in review.Rows)
            {
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$id", row.Food.Id);
                BindDatedFood(cmd, row.Food);
                cmd.Parameters.AddWithValue("$transfer", row.Transfer);
                cmd.Parameters.AddWithValue("$origin", (object?)row.Origin ?? DBNull.Value);
                if (cmd.ExecuteNonQuery() != 1) return false;
            }
        }
        else
        {
            bool copy = review.Action == BatchAction.Copy;
            cmd.CommandText = copy ? "DELETE FROM entries WHERE id=$id;" : "UPDATE entries SET day=$day, meal=$meal WHERE id=$id;";
            foreach (var row in copy ? receipt.After : review.Rows)
            {
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$id", row.Food.Id);
                if (!copy)
                {
                    cmd.Parameters.AddWithValue("$day", DayKey(row.Food.Day));
                    cmd.Parameters.AddWithValue("$meal", row.Food.Meal);
                }
                if (cmd.ExecuteNonQuery() != 1) return false;
            }
        }
        tx.Commit();
        return true;
    }
}
