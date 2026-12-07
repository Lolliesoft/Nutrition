using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string FastingTable = "fasting_timer";
    private const string FastingColumns =
        "id, start_minute, end_minute, automatic, schedule_from_ms, manual_start_ms, manual_end_ms, skipped_start_ms";

    private static void CreateFastingTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {FastingTable} (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                start_minute INTEGER NOT NULL CHECK (start_minute BETWEEN 0 AND 1439),
                end_minute INTEGER NOT NULL CHECK (end_minute BETWEEN 0 AND 1439 AND end_minute <> start_minute),
                automatic INTEGER NOT NULL CHECK (automatic IN (0,1)),
                schedule_from_ms INTEGER NOT NULL,
                manual_start_ms INTEGER,
                manual_end_ms INTEGER,
                skipped_start_ms INTEGER,
                CHECK ((manual_start_ms IS NULL AND manual_end_ms IS NULL) OR
                       (manual_start_ms IS NOT NULL AND manual_end_ms IS NOT NULL AND manual_end_ms >= manual_start_ms))
            );
            """;
        command.ExecuteNonQuery();
    }

    internal FastingPlan? ReadFastingPlan()
    {
        using var db = Open();
        return ReadFastingPlan(db, null);
    }

    private static FastingPlan? ReadFastingPlan(SqliteConnection db, SqliteTransaction? transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {FastingColumns} FROM {FastingTable} WHERE id = 1;";
        using var row = command.ExecuteReader();
        return row.Read() ? ReadFastingRow(row) : null;
    }

    private static FastingPlan ReadFastingRow(SqliteDataReader row)
    {
        try
        {
            var start = ReadTime(1);
            var end = ReadTime(2);
            var manualStart = ReadInstant(5);
            var manualEnd = ReadInstant(6);
            if (row.GetInt32(0) != 1 || start == end || manualStart.HasValue != manualEnd.HasValue || manualEnd < manualStart
                || row.GetInt32(3) is not (0 or 1) || ReadInstant(4) is not { } activeFrom)
                throw new InvalidDataException("The fasting schedule is unreadable.");

            return new(start, end, row.GetBoolean(3), activeFrom, manualStart is { } from && manualEnd is { } to
                ? new FastingWindow(from, to) : null, ReadInstant(7));
        }
        catch (ArgumentOutOfRangeException error)
        {
            throw new InvalidDataException("The fasting schedule is unreadable.", error);
        }

        TimeOnly ReadTime(int column) => TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(row.GetInt32(column)));
        DateTimeOffset? ReadInstant(int column) => row.IsDBNull(column) ? null
            : DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(column));
    }

    internal FastingPlan SaveFastingSchedule(TimeOnly start, TimeOnly end, bool automatic, DateTimeOffset now)
    {
        if (start == end)
            throw new ArgumentException("The fasting start and end times must differ.");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var prior = ReadFastingPlan(db, transaction);
        if (prior is not null && prior.Start == start && prior.End == end && prior.Automatic == automatic)
            return prior;
        var plan = new FastingPlan(start, end, automatic, now, prior?.Manual);
        WriteFastingPlan(db, transaction, plan);
        transaction.Commit();
        return plan;
    }

    internal FastingPlan? SetFastingRunning(bool running, DateTimeOffset now, TimeZoneInfo zone)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var prior = ReadFastingPlan(db, transaction);
        if (prior is null)
            return null;
        var updated = running ? prior.StartNow(now, zone) : prior.StopNow(now, zone);
        if (updated != prior)
        {
            WriteFastingPlan(db, transaction, updated);
            transaction.Commit();
        }
        return updated;
    }

    internal void RemoveFastingSchedule()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"DELETE FROM {FastingTable} WHERE id = 1;";
        command.ExecuteNonQuery();
    }

    private static void WriteFastingPlan(SqliteConnection db, SqliteTransaction transaction, FastingPlan plan)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO {FastingTable} ({FastingColumns})
            VALUES (1, $start, $end, $automatic, $schedule, $manualStart, $manualEnd, $skipped)
            ON CONFLICT (id) DO UPDATE SET start_minute = excluded.start_minute, end_minute = excluded.end_minute,
                automatic = excluded.automatic, schedule_from_ms = excluded.schedule_from_ms,
                manual_start_ms = excluded.manual_start_ms, manual_end_ms = excluded.manual_end_ms,
                skipped_start_ms = excluded.skipped_start_ms;
            """;
        command.Parameters.AddWithValue("$start", (int)plan.Start.ToTimeSpan().TotalMinutes);
        command.Parameters.AddWithValue("$end", (int)plan.End.ToTimeSpan().TotalMinutes);
        command.Parameters.AddWithValue("$automatic", plan.Automatic);
        command.Parameters.AddWithValue("$schedule", plan.ScheduleFrom.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$manualStart", AsValue(plan.Manual?.Start));
        command.Parameters.AddWithValue("$manualEnd", AsValue(plan.Manual?.End));
        command.Parameters.AddWithValue("$skipped", AsValue(plan.SkippedStart));
        command.ExecuteNonQuery();

        static object AsValue(DateTimeOffset? timestamp) => (object?)timestamp?.ToUnixTimeMilliseconds() ?? DBNull.Value;
    }
}
