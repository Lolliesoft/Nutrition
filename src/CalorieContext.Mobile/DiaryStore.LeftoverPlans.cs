using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private static void UpgradeLeftoverPlans(SqliteCommand command)
    {
        command.CommandText = "SELECT 1 FROM pragma_table_info('planned_entries') WHERE name = 'leftover_id';";
        if (command.ExecuteScalar() is null)
        {
            command.CommandText = "ALTER TABLE planned_entries ADD COLUMN leftover_id TEXT REFERENCES leftovers(id);";
            command.ExecuteNonQuery();
        }
        command.CommandText = """
            CREATE INDEX IF NOT EXISTS planned_leftovers ON planned_entries(leftover_id)
            WHERE leftover_id IS NOT NULL;
            """;
        command.ExecuteNonQuery();
    }

    // Reservations are the linked draft rows themselves. Deleting a draft releases its portion.
    private static void AttachLeftoverPlans(SqliteCommand command, List<LeftoverBatch> batches, string? id)
    {
        command.Parameters.Clear();
        if (id is not null)
            command.Parameters.AddWithValue("$id", id);
        command.CommandText = $"SELECT {DraftColumns} FROM main.planned_entries WHERE " +
            (id is null ? "leftover_id IS NOT NULL" : "leftover_id = $id") + " ORDER BY day, id;";
        var plans = ReadEntries(command, EntryDestination.Draft).GroupBy(entry => entry.LeftoverId!)
            .ToDictionary(group => group.Key, group => group.ToArray());
        for (int i = 0; i < batches.Count; i++)
        {
            var batch = batches[i];
            if (!plans.Remove(batch.Id, out var entries))
                continue;

            double reserved = 0;
            foreach (var draft in entries)
            {
                reserved += CheckedServings(batch, draft);
                if (!double.IsFinite(reserved) || IngredientCheck.Difference(reserved, batch.Remaining) > 0)
                    throw new InvalidDataException("A planned portion does not match its leftover batch.");
            }
            batches[i] = batch with
            {
                Reserved = Math.Min(reserved, batch.Remaining),
                PlanCount = entries.Length,
                Schedule = string.Join("\n", entries.Select(entry => $"{entry.Day:MMM d, yyyy} · {entry.Description}"))
            };
        }
        if (plans.Count > 0)
            throw new InvalidDataException("A meal plan refers to a missing leftover batch.");
    }

    private static double CheckedServings(LeftoverBatch batch, DiaryEntry draft)
    {
        double count = batch.PlannedServings(draft);
        if (string.IsNullOrWhiteSpace(draft.Meal) || draft.Name != batch.Name || draft.FoodId.HasValue
            || draft.Serving != "1 serving" || draft.Nutrition != batch.PerServing.Scale(count))
            throw new InvalidDataException("A planned portion does not match its leftover batch.");
        return count;
    }

    internal LeftoverBatch? ReadLeftover(string id)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return ReadLeftovers(command, id).SingleOrDefault();
    }

    private static bool DraftMatches(SqliteCommand command, DiaryEntry reviewed)
    {
        command.Parameters.Clear();
        command.CommandText = $"SELECT {DraftColumns} FROM planned_entries WHERE id = $id AND day = $source;";
        command.Parameters.AddWithValue("$id", reviewed.Id);
        command.Parameters.AddWithValue("$source", DayKey(reviewed.Day));
        return ReadEntries(command, EntryDestination.Draft).SingleOrDefault() == reviewed;
    }

    private static void InsertDraft(SqliteCommand command, DiaryEntry entry)
    {
        if (entry.LeftoverId is null)
        {
            command.CommandText = InsertEntry(EntryDestination.Draft);
            WriteEntry(command, entry);
            return;
        }

        command.Parameters.Clear();
        command.CommandText = $"""
            INSERT INTO planned_entries (day, meal, {FoodColumns}, leftover_id)
            VALUES ($day, $meal, $name, $grams, $food, $calories, $protein, $carbs, $fat, $serving, $quantity, $details, $batch);
            """;
        BindDatedFood(command, entry);
        command.Parameters.AddWithValue("$batch", entry.LeftoverId);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("The planned portion could not be saved.");
    }

    internal bool TryPlanLeftovers(LeftoverBatch reviewed, double amount, PortionUnit unit, DateOnly day, string meal,
        DiaryEntry? editing = null)
    {
        if (string.IsNullOrWhiteSpace(meal) || (editing is not null && editing.LeftoverId != reviewed.Id))
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (editing is not null && !DraftMatches(command, editing))
            return false;
        var current = ReadLeftovers(command, reviewed.Id).SingleOrDefault();
        if (current is null || current != reviewed || current.FreePortion(amount, unit, editing) is not { } portion)
            return false;

        var planned = current.ForPlan(portion, day, meal);
        if (editing is null)
            InsertDraft(command, planned);
        else
        {
            command.CommandText = UpdateEntry(EntryDestination.Draft, changeDay: true);
            WriteEntry(command, planned with { Id = editing.Id });
        }
        transaction.Commit();
        return true;
    }

    internal bool TryReleaseLeftovers(DiaryEntry reviewed)
    {
        if (!reviewed.HasLeftover)
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (!DraftMatches(command, reviewed))
            return false;
        command.CommandText = "DELETE FROM planned_entries WHERE id = $id AND day = $source;";
        if (command.ExecuteNonQuery() != 1)
            return false;
        transaction.Commit();
        return true;
    }

    // Check every linked batch before writing the diary. One batch may supply several meals on this day.
    private static List<(LeftoverBatch Batch, double Remaining)> PlanDeductions(SqliteCommand command, IReadOnlyList<DiaryEntry> draft)
    {
        var result = new List<(LeftoverBatch, double)>();
        foreach (var group in draft.Where(item => item.HasLeftover).GroupBy(item => item.LeftoverId!))
        {
            var batch = ReadLeftovers(command, group.Key).SingleOrDefault()
                ?? throw new InvalidOperationException("A leftover batch changed. Review the plan again.");
            double used = group.Sum(batch.PlannedServings);
            double remaining = IngredientCheck.Difference(batch.Remaining, used);
            if (remaining >= batch.Remaining || (remaining == 0 && batch.PlanCount > group.Count()))
                throw new InvalidOperationException("Check the planned amounts for " + batch.Name + ".");
            result.Add((batch, remaining));
        }
        return result;
    }
}
