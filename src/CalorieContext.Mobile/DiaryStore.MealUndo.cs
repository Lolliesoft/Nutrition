using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record MealLogUndo(string Token, DateOnly Day, string? Meal, int Count, bool HasLeftovers);

internal sealed partial class DiaryStore
{
    private const string MealUndoEntries = "plan_log_entries";
    private const string MealUndoBatches = "plan_log_batches";
    private const string ClearMealUndo = "DELETE FROM plan_log_entries; DELETE FROM plan_log_batches;";

    private static void CreateMealUndo(SqliteCommand command)
    {
        CreateLeftoverTable(command, MealUndoBatches);
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS plan_log_entries (
                entry_id INTEGER PRIMARY KEY,
                draft_id INTEGER NOT NULL UNIQUE,
                batch_id TEXT,
                token TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();

        // Any writer (including import) changing a linked food or batch invalidates the entire action.
        foreach (var action in new[] { "UPDATE", "DELETE", "INSERT" })
        {
            string row = action == "INSERT" ? "NEW" : "OLD";
            command.CommandText = $"""
                CREATE TRIGGER IF NOT EXISTS plan_undo_food_{action} AFTER {action} ON entries
                WHEN EXISTS(SELECT 1 FROM plan_log_entries WHERE entry_id = {row}.id)
                BEGIN {ClearMealUndo} END;
                CREATE TRIGGER IF NOT EXISTS plan_undo_batch_{action} AFTER {action} ON leftovers
                WHEN EXISTS(SELECT 1 FROM plan_log_batches WHERE id = {row}.id)
                BEGIN {ClearMealUndo} END;
                """;
            command.ExecuteNonQuery();
        }
    }

    private static void SaveMealLogUndo(SqliteCommand command, IReadOnlyList<DiaryEntry> draft,
        List<long> loggedIds, List<(LeftoverBatch Batch, double Remaining)> deductions)
    {
        command.Parameters.Clear();
        command.CommandText = ClearMealUndo;
        command.ExecuteNonQuery();
        foreach (var (batch, _) in deductions)
            if (!InsertLeftovers(command, batch, MealUndoBatches))
                throw new InvalidDataException("Could not save the original leftover portions.");

        // INSERT ... SELECT allocates ids in draft order. RETURNING can report them out of order.
        loggedIds.Sort();
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO plan_log_entries (entry_id, draft_id, batch_id, token)
            VALUES ($entry, $draft, $batch, $token);
            """;
        command.Parameters.AddWithValue("$token", Guid.NewGuid().ToString("N"));
        var entry = command.Parameters.Add("$entry", SqliteType.Integer);
        var original = command.Parameters.Add("$draft", SqliteType.Integer);
        var batchId = command.Parameters.Add("$batch", SqliteType.Text);
        for (int i = 0; i < draft.Count; i++)
        {
            entry.Value = loggedIds[i];
            original.Value = draft[i].Id;
            batchId.Value = (object?)draft[i].LeftoverId ?? DBNull.Value;
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidDataException("Could not save the original meal plan.");
        }
    }

    private static MealLogUndo? ReadMealLogUndo(SqliteCommand command)
    {
        command.Parameters.Clear();
        command.CommandText = """
            SELECT l.token, e.day, e.meal, l.batch_id, l.entry_id, l.draft_id
            FROM main.plan_log_entries l LEFT JOIN main.entries e ON e.id = l.entry_id;
            """;
        using var rows = command.ExecuteReader();
        MealLogUndo? result = null;
        while (rows.Read())
        {
            if (rows[0] is not string token || !Guid.TryParseExact(token, "N", out _)
                || rows[1] is not string day || rows[2] is not string meal || string.IsNullOrWhiteSpace(meal)
                || rows[3] is not (DBNull or string) || rows[4] is not (long and > 0) || rows[5] is not (long and > 0))
                throw new InvalidDataException("The last logged plan refers to an invalid diary entry.");
            DateOnly date = ReadDayKey(day);
            if (result is not null && (result.Token != token || result.Day != date))
                throw new InvalidDataException("The last logged plan contains unrelated diary entries.");
            result = new(token, date, result is null || result.Meal == meal ? meal : null,
                (result?.Count ?? 0) + 1, !rows.IsDBNull(3) || result?.HasLeftovers == true);
        }
        return result;
    }

    private static (IReadOnlyList<DiaryEntry> Entries, List<LeftoverBatch> Batches) ValidateMealLog(SqliteCommand command)
    {
        var undo = ReadMealLogUndo(command);
        var batches = ReadLeftovers(command, includePlans: false, table: MealUndoBatches);
        if (undo is null && batches.Count == 0)
            return ([], batches);
        command.CommandText = """
            SELECT 1 FROM main.plan_log_entries l JOIN main.planned_entries p ON p.id = l.draft_id LIMIT 1;
            """;
        if (command.ExecuteScalar() is not null)
            throw new InvalidDataException("A logged meal already exists in the plan.");
        command.CommandText = $"""
            SELECT {EntryColumns}, l.batch_id FROM main.plan_log_entries l
            JOIN main.entries e ON e.id = l.entry_id ORDER BY l.draft_id;
            """;
        var entries = ReadEntries(command, EntryDestination.Draft);
        var portions = entries.Where(e => e.HasLeftover).ToLookup(e => e.LeftoverId!);
        if (entries.Count != undo?.Count || portions.Count != batches.Count)
            throw new InvalidDataException("The original meal or its leftover portions are incomplete.");
        foreach (var batch in batches)
        {
            double used = portions[batch.Id].Sum(entry => CheckedServings(batch, entry));
            double remaining = IngredientCheck.Difference(batch.Remaining, used);
            var current = ReadLeftovers(command, batch.Id, includePlans: false).SingleOrDefault();
            if (!(used > 0) || !double.IsFinite(used) || IngredientCheck.Difference(used, batch.Remaining) > 0
                || current != (remaining == 0 ? null : batch with { Remaining = remaining }))
                throw new InvalidDataException("The last logged plan no longer matches the leftover portions.");
        }
        return (entries, batches);
    }

    internal bool TryUndoMealLog(MealLogUndo reviewed)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (ReadMealLogUndo(command) != reviewed)
            return false;
        var (entries, batches) = ValidateMealLog(command);
        command.CommandText = "DELETE FROM plan_log_batches;";
        command.ExecuteNonQuery();
        foreach (var batch in batches)
        {
            command.Parameters.Clear();
            command.CommandText = "UPDATE leftovers SET remaining = $amount WHERE id = $id;";
            command.Parameters.AddWithValue("$amount", batch.Remaining);
            command.Parameters.AddWithValue("$id", batch.Id);
            if (command.ExecuteNonQuery() == 0 && !InsertLeftovers(command, batch))
                throw new InvalidDataException("The original leftovers could not be restored.");
        }
        command.Parameters.Clear();
        command.CommandText = $"""
            INSERT INTO planned_entries ({DraftColumns})
            SELECT l.draft_id, day, meal, {FoodColumns}, l.batch_id FROM plan_log_entries l
            JOIN entries e ON e.id = l.entry_id ORDER BY l.draft_id;
            """;
        if (command.ExecuteNonQuery() != reviewed.Count)
            return false;
        foreach (var batch in batches)
            ReadLeftovers(command, batch.Id); // Validate all reservations, including later plans.

        command.Parameters.Clear();
        command.CommandText = "DELETE FROM plan_log_entries;";
        command.ExecuteNonQuery();
        command.CommandText = "DELETE FROM entries WHERE id = $id;";
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        foreach (var entry in entries)
        {
            id.Value = entry.Id;
            if (command.ExecuteNonQuery() != 1)
                return false;
        }
        transaction.Commit();
        return true;
    }
}
