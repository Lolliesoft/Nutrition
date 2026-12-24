using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record MealPlan(IReadOnlyList<DiaryEntry> Draft, IReadOnlyList<DiaryEntry> Logged, DiaryTargets Targets)
{
    internal IReadOnlyList<DiaryEntry> ProjectedEntries(long? replacingDraftId = null) =>
        Logged.Concat(Draft.Where(entry => entry.Id != replacingDraftId)).ToArray();

    internal DiaryDaySummary Project() => DiaryDaySummary.Create(ProjectedEntries(), Targets);
}

internal readonly record struct MealPlanWeek(DateOnly First, DateOnly Last)
{
    internal string DateRange => $"{First.ToString(First.Year == Last.Year ? "MMM d" : "MMM d, yyyy")} – {Last:MMM d, yyyy}";

    internal static MealPlanWeek Containing(DateOnly day) =>
        Containing(day, System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);

    internal static MealPlanWeek Containing(DateOnly day, DayOfWeek firstDayOfWeek)
    {
        int offset = ((int)day.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
        int first = day.DayNumber - offset;
        return new(DateOnly.FromDayNumber(Math.Max(DateOnly.MinValue.DayNumber, first)),
            DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, first + 6)));
    }
}

internal sealed record MealPlanWeekDay(DateOnly Day, MealPlan Plan)
{
    internal IReadOnlyList<DiaryEntry> Draft => Plan.Draft;
    internal DiaryDaySummary Projection { get; } = Plan.Project();
    internal LoggedNutrient ProjectedCalories => Projection.Calories.Logged;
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
        return ReadMealPlan(db, transaction, day);
    }

    private static MealPlan ReadMealPlan(SqliteConnection db, SqliteTransaction transaction, DateOnly day) =>
        new(ReadDay(db, day, transaction, EntryDestination.Draft), ReadDay(db, day, transaction), PlanFor(db, transaction, day).Targets);

    internal IReadOnlyList<MealPlanWeekDay> ReadMealPlanWeek(MealPlanWeek week)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadMealPlanWeek(db, transaction, week);
    }

    private static IReadOnlyList<MealPlanWeekDay> ReadMealPlanWeek(SqliteConnection db, SqliteTransaction transaction, MealPlanWeek week)
    {
        var drafts = ReadDiaryRange(db, transaction, week.First, week.Last, EntryDestination.Draft).ToLookup(entry => entry.Day);
        var logged = ReadDiaryRange(db, transaction, week.First, week.Last).ToLookup(entry => entry.Day);
        var plans = PlansFor(db, transaction, week.First, week.Last);
        var days = new List<MealPlanWeekDay>();
        for (int number = week.First.DayNumber; number <= week.Last.DayNumber; number++)
        {
            var date = DateOnly.FromDayNumber(number);
            days.Add(new(date, new MealPlan(drafts[date].ToArray(), logged[date].ToArray(), plans(date).Targets)));
        }
        return days;
    }

    internal IReadOnlySet<DateOnly> ReadDraftDays(DateOnly month) => ReadEntryDays(month, EntryDestination.Draft);

    internal void AppendMealDrafts(IReadOnlyList<DiaryEntry> portions)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InsertEntry(EntryDestination.Draft);
        foreach (var portion in portions)
            WriteEntry(command, portion with { Id = 0 });
        transaction.Commit();
    }

    internal bool TryMoveMealDraft(DiaryEntry reviewed, DateOnly day, string meal)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (string.IsNullOrWhiteSpace(meal) || !DraftMatches(command, reviewed))
            return false;

        command.CommandText = "UPDATE planned_entries SET day = $day, meal = $meal WHERE id = $id AND day = $source;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.Parameters.AddWithValue("$meal", meal);
        if (command.ExecuteNonQuery() != 1)
            return false;
        transaction.Commit();
        return true;
    }

    private static Dictionary<DateOnly, MealDraftSnapshot> ReadDraftTransfers(SqliteTransaction transaction, DateOnly from, DateOnly through) =>
        MealDraftSyncStorage.ReadDrafts(transaction, EntryTable(EntryDestination.Draft), EntryColumns, from, through, row =>
        {
            var entry = ReadEntry(row);
            return (entry.Day, DraftFood(entry));
        });

    private static void WriteTransferredDraft(SqliteTransaction transaction, MealDraftSnapshot draft)
    {
        var db = transaction.Connection!;
        var previous = ReadDay(db, draft.Day, transaction, EntryDestination.Draft).GroupBy(DraftFood)
            .ToDictionary(group => group.Key, group => new Queue<DiaryEntry>(group));
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {EntryTable(EntryDestination.Draft)} WHERE day=$day;";
        command.Parameters.AddWithValue("$day", DayKey(draft.Day));
        command.ExecuteNonQuery();

        foreach (var item in draft.Foods)
        {
            var entry = previous.TryGetValue(item, out var matches) && matches.TryDequeue(out var local)
                ? local : ToSavedMealEntry(item.Food, item.Meal);
            // Keep an exact local match linked, without inventing reservations for incoming foods.
            InsertDraft(command, entry with { Id = 0, Day = draft.Day });
        }
    }

    private static MealDraftFood DraftFood(DiaryEntry entry) => new(entry.Meal, SavedMealFood(entry));

    internal IReadOnlyList<DiaryEntry> ReadEntryContext(DateOnly day, EntryDestination destination, long? replacingId = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadEntryContext(db, tx, day, destination, replacingId);
    }

    private static IReadOnlyList<DiaryEntry> ReadEntryContext(SqliteConnection db, SqliteTransaction tx,
        DateOnly day, EntryDestination destination, long? replacingId)
    {
        // Logged and draft ids can overlap. Only replace a row in its own table.
        var logged = ReadDay(db, day, tx);
        if (destination == EntryDestination.Draft)
            return [.. logged, .. ReadDay(db, day, tx, destination).Where(row => row.Id != replacingId)];
        return replacingId.HasValue ? logged.Where(row => row.Id != replacingId).ToArray() : logged;
    }

    internal bool TryMovePlannedMeal(IReadOnlyList<DiaryEntry> reviewed, DateOnly day, string meal)
    {
        if (reviewed.Count == 0 || string.IsNullOrWhiteSpace(meal))
            return false;
        var source = reviewed[0];
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var draft = ReadDay(db, source.Day, transaction, EntryDestination.Draft);
        if (!draft.Where(f => f.Meal == source.Meal).SequenceEqual(reviewed))
            return false;
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE planned_entries SET day=$day, meal=$meal WHERE day=$source AND meal=$original;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.Parameters.AddWithValue("$meal", meal);
        command.Parameters.AddWithValue("$source", DayKey(source.Day));
        command.Parameters.AddWithValue("$original", source.Meal);
        if (command.ExecuteNonQuery() != reviewed.Count)
            return false;
        if (source.Day != day && draft.Count == reviewed.Count)
            MealDraftSyncStorage.RecordLoggedDraft(transaction, source.Day);
        transaction.Commit();
        return true;
    }

    internal int AddPlanToDiary(DateOnly day, IReadOnlyList<DiaryEntry> reviewedDraft) =>
        FinishPlan(day, reviewedDraft, null, log: true);

    internal int FinishPlannedMeal(DateOnly day, string meal, IReadOnlyList<DiaryEntry> reviewed, bool log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(meal);
        return FinishPlan(day, reviewed, meal, log);
    }

    private int FinishPlan(DateOnly day, IReadOnlyList<DiaryEntry> reviewedDraft, string? meal, bool log)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var all = ReadDay(db, day, transaction, EntryDestination.Draft);
        var draft = meal is null ? all : all.Where(food => food.Meal == meal).ToArray();
        if (draft.Count == 0)
            return 0;
        if (!draft.SequenceEqual(reviewedDraft))
            throw new InvalidOperationException("The draft changed. Review it and try again.");

        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var deductions = log ? PlanDeductions(command, draft) : [];
        // Freeze the whole original day before the first meal leaves the draft.
        // A user-saved comparison takes precedence, including after undo and re-log.
        if (log) CapturePlan(command, day);
        var loggedIds = new List<long>(draft.Count);
        command.Parameters.Clear();
        string where = meal is null ? "day = $day" : "day = $day AND meal = $meal";
        command.Parameters.AddWithValue("$day", DayKey(day));
        if (meal is not null)
            command.Parameters.AddWithValue("$meal", meal);
        if (log)
        {
            command.CommandText = $"""
                INSERT INTO entries (day, meal, {FoodColumns})
                SELECT day, meal, {FoodColumns} FROM planned_entries WHERE {where} ORDER BY id RETURNING id;
                """;
            using var inserted = command.ExecuteReader();
            while (inserted.Read())
                loggedIds.Add(inserted.GetInt64(0));
            if (loggedIds.Count != draft.Count)
                throw new InvalidOperationException("Some foods could not be logged. Review this draft.");
        }
        command.CommandText = $"DELETE FROM planned_entries WHERE {where};";
        if (command.ExecuteNonQuery() != draft.Count)
            throw new InvalidOperationException("The draft changed. Review it and try again.");
        foreach (var (batch, remaining) in deductions)
            if (!ConsumeLeftovers(command, batch.Id, remaining))
                throw new InvalidOperationException("A leftover batch changed. Review the plan again.");
        if (log)
            SaveMealLogUndo(command, draft, loggedIds, deductions);
        if (all.Count == draft.Count)
            MealDraftSyncStorage.RecordLoggedDraft(transaction, day);
        CommitFoodLog(transaction, day, loggedIds.Count);
        return draft.Count;
    }
}
