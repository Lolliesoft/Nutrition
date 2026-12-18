using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string ReferenceTable = "plan_reference_entries";

    private static void CreatePlanReferences(SqliteCommand command)
    {
        // The original draft id is only an ordering key. No reservation, sync
        // identity or foreign key should outlive the active draft.
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {ReferenceTable} (
                id INTEGER NOT NULL, day TEXT NOT NULL, meal TEXT NOT NULL, name TEXT NOT NULL,
                grams REAL, food_id INTEGER, calories REAL, protein REAL, carbs REAL, fat REAL,
                serving TEXT, quantity REAL, nutrition_details TEXT, PRIMARY KEY (day, id)
            ) WITHOUT ROWID;
            """;
        command.ExecuteNonQuery();
    }

    private static int CapturePlan(SqliteCommand command, DateOnly day)
    {
        command.Parameters.Clear();
        command.CommandText = $"""
            INSERT INTO {ReferenceTable} ({EntryColumns})
            SELECT {EntryColumns} FROM planned_entries WHERE day=$day
            AND NOT EXISTS (SELECT 1 FROM {ReferenceTable} WHERE day=$day);
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        return command.ExecuteNonQuery();
    }

    internal PlanComparison ReadPlanComparison(MealPlanWeek range)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var days = ReadMealPlanWeek(db, tx, range);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"SELECT {EntryColumns} FROM {ReferenceTable} WHERE day BETWEEN $first AND $last ORDER BY day,id;";
        command.Parameters.AddWithValue("$first", DayKey(range.First));
        command.Parameters.AddWithValue("$last", DayKey(range.Last));
        var saved = ReadEntries(command).ToLookup(f => f.Day);
        var fields = SwapLine.Fields(ReadDiaryNutrients(db, tx), ReadHealthAdvisorSettings(db, tx)).ToArray();
        return new(range, days.Select(d => new PlanComparisonDay(d.Day, saved[d.Day].ToArray(), d.Draft,
            d.Plan.Logged)).ToArray(), fields, Volatile.Read(ref swapGeneration));
    }

    internal bool TrySaveComparison(PlanComparison report, DateOnly? onlyDay = null)
    {
        var days = report.Days.Where(d => d.CanSave && (onlyDay == null || d.Day == onlyDay)).ToArray();
        if (days.Length == 0) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (report.Generation != Volatile.Read(ref swapGeneration)) return false;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        foreach (var day in days)
        {
            if (!day.Draft.SequenceEqual(ReadDay(db, day.Day, tx, EntryDestination.Draft)) ||
                CapturePlan(command, day.Day) != day.Draft.Count) return false;
        }
        tx.Commit();
        return true;
    }

    internal bool TryForgetComparison(PlanComparison report, DateOnly day)
    {
        var original = report.Days.Single(d => d.Day == day).Saved;
        if (original.Count == 0) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (report.Generation != Volatile.Read(ref swapGeneration)) return false;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"SELECT {EntryColumns} FROM {ReferenceTable} WHERE day=$day ORDER BY id;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        if (!original.SequenceEqual(ReadEntries(command))) return false;
        command.CommandText = $"DELETE FROM {ReferenceTable} WHERE day=$day;";
        if (command.ExecuteNonQuery() != original.Count) return false;
        tx.Commit();
        return true;
    }

    private static int ValidatePlanReferences(SqliteCommand command)
    {
        command.CommandText = $"SELECT {EntryColumns} FROM {ReferenceTable} ORDER BY day,id;";
        using var rows = command.ExecuteReader();
        DateOnly? previous = null;
        int days = 0;
        while (rows.Read())
        {
            var food = ReadEntry(rows);
            if (food.Id <= 0 || string.IsNullOrWhiteSpace(food.Name) || string.IsNullOrWhiteSpace(food.Meal) ||
                !Recipe.HasFiniteAmounts(food.Nutrition) || food.Grams <= 0 || food.Quantity <= 0)
                throw new InvalidDataException("An unreadable food was found in a saved comparison.");
            if (food.Day != previous) days++;
            previous = food.Day;
        }
        return days;
    }
}
