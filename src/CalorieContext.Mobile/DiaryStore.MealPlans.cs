using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record MealPlan(IReadOnlyList<DiaryEntry> Draft, IReadOnlyList<DiaryEntry> Logged, DiaryTargets Targets)
{
    internal IReadOnlyList<DiaryEntry> ProjectedEntries(long? replacingDraftId = null) =>
        Logged.Concat(Draft.Where(entry => entry.Id != replacingDraftId)).ToArray();
}

internal sealed partial class DiaryStore
{
    private static void CreatePlannedEntryTable(SqliteCommand command)
    {
        command.CommandText = """
            CREATE TABLE planned_entries (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL,
                meal TEXT NOT NULL,
                name TEXT NOT NULL,
                grams REAL,
                food_id INTEGER,
                calories REAL,
                protein REAL,
                carbs REAL,
                fat REAL,
                serving TEXT,
                quantity REAL,
                nutrition_details TEXT
            );
            CREATE INDEX planned_entries_day ON planned_entries (day);
            """;
        command.ExecuteNonQuery();
    }

    internal MealPlan ReadMealPlan(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return new MealPlan(ReadDay(db, day, transaction, EntryDestination.Draft), ReadDay(db, day, transaction),
            DiaryTargets.Read(db, transaction));
    }

    internal IReadOnlySet<DateOnly> ReadDraftDays(DateOnly month) => ReadEntryDays(month, EntryDestination.Draft);

    internal IReadOnlyList<DiaryEntry> ReadEntryContext(DateOnly day, EntryDestination destination, long? replacingId = null)
    {
        if (destination == EntryDestination.Draft)
            return ReadMealPlan(day).ProjectedEntries(replacingId);
        var entries = ReadDay(day);
        return replacingId.HasValue ? entries.Where(entry => entry.Id != replacingId).ToArray() : entries;
    }

    internal int AddPlanToDiary(DateOnly day, IReadOnlyList<DiaryEntry> reviewedDraft)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var draft = ReadDay(db, day, transaction, EntryDestination.Draft);
        if (draft.Count == 0)
            return 0;
        if (!draft.SequenceEqual(reviewedDraft))
            throw new InvalidOperationException("The draft changed. Review it and try again.");

        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO entries (day, meal, {FoodColumns})
            SELECT day, meal, {FoodColumns} FROM planned_entries WHERE day = $day ORDER BY id;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        int added = command.ExecuteNonQuery();
        command.CommandText = "DELETE FROM planned_entries WHERE day = $day;";
        command.ExecuteNonQuery();
        transaction.Commit();
        return added;
    }
}
