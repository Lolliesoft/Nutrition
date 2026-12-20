using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

internal static class ActivityDiaryStorage
{
    internal const string Table = "activity_diary_transfer";
    internal const string LinkColumns = "transfer_id, activity_id, day";
    internal const string ActivityColumns = "name, minutes, calories, energy_method, estimate_weight, estimate_rate, estimate_met";

    internal static void EnsureTable(SqliteCommand command, string activityTable)
    {
        // A NULL activity ID records a removal without reusing the activity's transfer ID.
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {Table} (
                transfer_id TEXT NOT NULL PRIMARY KEY CHECK (length(transfer_id) = 32),
                activity_id INTEGER UNIQUE REFERENCES {activityTable}(id) ON DELETE SET NULL,
                day TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_activity_diary_transfer_day ON {Table}(day);
            """;
        command.ExecuteNonQuery();
    }

    internal static DiaryTransferActivity[] Export(SqliteTransaction transaction, string activityTable, DateOnly from, DateOnly through)
    {
        using var command = Command(transaction);
        command.Parameters.AddWithValue("$first", Key(from));
        command.Parameters.AddWithValue("$last", Key(through));
        command.CommandText = $"""
            INSERT INTO {Table} ({LinkColumns})
            SELECT lower(hex(randomblob(16))), activity.id, activity.day FROM {activityTable} AS activity
            WHERE activity.day BETWEEN $first AND $last
                AND NOT EXISTS (SELECT 1 FROM {Table} AS link WHERE link.activity_id = activity.id);
            """;
        command.ExecuteNonQuery();
        return Read(command, activityTable, "WHERE link.day BETWEEN $first AND $last ORDER BY link.day, link.transfer_id");
    }

    internal static ActivityDiaryChange[] Plan(SqliteTransaction transaction, string activityTable, IReadOnlyList<DiaryTransferActivity> incoming)
    {
        if (incoming.Count == 0)
            return [];
        using var command = Command(transaction);
        // An incoming edit can move an activity to another date. Match its ID across the entire diary.
        var ids = incoming.Select(activity => activity.Id).ToHashSet();
        return ActivityDiaryTransfer.Compare(incoming, Read(command, activityTable, ids: ids).ToDictionary(activity => activity.Id));
    }

    internal static (int Updated, int Kept, DateOnly? LatestDay) Apply(SqliteTransaction transaction, string activityTable,
        IReadOnlyList<ActivityDiaryChange> changes, IReadOnlyDictionary<Guid, ActivityDiaryChoice> choices)
    {
        int updated = 0;
        DateOnly? latest = null;
        foreach (var change in changes)
        {
            if (!choices[change.Incoming.Id].UseIncoming)
                continue;
            Write(transaction, activityTable, change.Incoming);
            updated++;
            latest = change.Day;
        }
        return (updated, changes.Count - updated, latest);
    }

    internal static DiaryActivity ReadActivity(SqliteDataReader row, int column = 0)
    {
        var method = row.GetString(column + 3);
        var activity = new DiaryActivity(row.GetString(column), row.GetDouble(column + 1), method == ActivityDiaryTransfer.UnavailableEnergy
            ? null : new(row.GetDouble(column + 2), method, Amount(column + 4), Amount(column + 5), Amount(column + 6)));
        if (!ActivityDiaryTransfer.IsValid(activity))
            throw new InvalidDataException("The diary contains an unreadable activity.");
        return activity;

        double? Amount(int index) => row.IsDBNull(index) ? null : row.GetDouble(index);
    }

    internal static void ValidateBackup(SqliteCommand command, string activityTable)
    {
        Read(command, activityTable);
        command.CommandText = $"SELECT {ActivityColumns} FROM main.{activityTable};";
        using var rows = command.ExecuteReader();
        while (rows.Read())
            ReadActivity(rows);
    }

    private static DiaryTransferActivity[] Read(SqliteCommand command, string activityTable, string filter = "", HashSet<Guid>? ids = null)
    {
        command.CommandText = $"""
            SELECT link.transfer_id, link.day, activity.id, {ActivityColumns}, activity.day
            FROM {Table} AS link LEFT JOIN {activityTable} AS activity ON activity.id = link.activity_id
            {filter};
            """;
        using var rows = command.ExecuteReader();
        var result = new List<DiaryTransferActivity>();
        while (rows.Read())
        {
            if (!Guid.TryParseExact(rows.GetString(0), "N", out var id) || id == Guid.Empty)
                throw new InvalidDataException("The diary contains an unreadable activity transfer ID.");
            if (ids is not null && !ids.Contains(id))
                continue;
            if (!DateOnly.TryParseExact(rows.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
                !rows.IsDBNull(2) && rows.GetString(10) != rows.GetString(1))
                throw new InvalidDataException("The diary contains an unreadable activity date.");
            result.Add(new(id, day, rows.IsDBNull(2) ? null : ReadActivity(rows, 3)));
        }
        return result.ToArray();
    }

    private static void Write(SqliteTransaction transaction, string activityTable, DiaryTransferActivity activity)
    {
        using var command = Command(transaction);
        command.Parameters.AddWithValue("$transfer", activity.Id.ToString("N"));
        command.Parameters.AddWithValue("$day", Key(activity.Day));
        long? rowId = null;
        if (activity.Value is { } entry)
        {
            command.CommandText = $"""
                INSERT INTO {activityTable} (id, day, {ActivityColumns})
                VALUES ((SELECT activity_id FROM {Table} WHERE transfer_id = $transfer), $day,
                    $name, $minutes, $calories, $method, $weight, $rate, $met)
                ON CONFLICT (id) DO UPDATE SET day = excluded.day, name = excluded.name, minutes = excluded.minutes,
                    calories = excluded.calories, energy_method = excluded.energy_method,
                    estimate_weight = excluded.estimate_weight, estimate_rate = excluded.estimate_rate, estimate_met = excluded.estimate_met
                RETURNING id;
                """;
            command.Parameters.AddWithValue("$name", entry.Name);
            command.Parameters.AddWithValue("$minutes", entry.Minutes);
            command.Parameters.AddWithValue("$calories", entry.Energy?.Calories ?? 0);
            command.Parameters.AddWithValue("$method", entry.Energy?.Method ?? ActivityDiaryTransfer.UnavailableEnergy);
            command.Parameters.AddWithValue("$weight", (object?)entry.Energy?.Weight ?? DBNull.Value);
            command.Parameters.AddWithValue("$rate", (object?)entry.Energy?.Rate ?? DBNull.Value);
            command.Parameters.AddWithValue("$met", (object?)entry.Energy?.Met ?? DBNull.Value);
            rowId = (long)command.ExecuteScalar()!;
        }
        else
        {
            command.CommandText = $"DELETE FROM {activityTable} WHERE id = (SELECT activity_id FROM {Table} WHERE transfer_id = $transfer);";
            command.ExecuteNonQuery();
        }

        command.CommandText = $"""
            INSERT INTO {Table} ({LinkColumns}) VALUES ($transfer, $id, $day)
            ON CONFLICT (transfer_id) DO UPDATE SET activity_id = excluded.activity_id, day = excluded.day;
            """;
        command.Parameters.AddWithValue("$id", (object?)rowId ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static SqliteCommand Command(SqliteTransaction transaction)
    {
        var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        return command;
    }
}
