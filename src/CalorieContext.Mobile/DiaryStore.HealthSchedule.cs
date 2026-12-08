using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string HealthEventTable = "health_events";
    private const string HealthEventColumns =
        "id, revision, uid, title, kind, starts, ends, all_day, zone_id, location, notes, repeat_kind, repeat_interval, repeat_count, repeat_until, reminder_minutes";
    internal const int HealthEventTitleLimit = 120;
    internal const int HealthEventLocationLimit = 240;
    internal const int HealthEventNotesLimit = 2000;

    private static void CreateHealthSchedule(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {HealthEventTable} (
                id INTEGER PRIMARY KEY,
                revision INTEGER NOT NULL CHECK (revision > 0),
                uid TEXT NOT NULL UNIQUE,
                title TEXT NOT NULL CHECK (length(trim(title)) BETWEEN 1 AND {HealthEventTitleLimit}),
                kind INTEGER NOT NULL CHECK (kind BETWEEN 0 AND 6),
                starts TEXT NOT NULL,
                ends TEXT NOT NULL CHECK (ends > starts),
                all_day INTEGER NOT NULL CHECK (all_day IN (0, 1)),
                zone_id TEXT NOT NULL,
                location TEXT NOT NULL CHECK (length(location) <= {HealthEventLocationLimit}),
                notes TEXT NOT NULL CHECK (length(notes) <= {HealthEventNotesLimit}),
                repeat_kind INTEGER NOT NULL CHECK (repeat_kind BETWEEN 0 AND 3),
                repeat_interval INTEGER NOT NULL CHECK (repeat_interval >= 1),
                repeat_count INTEGER CHECK (repeat_count >= 1),
                repeat_until TEXT,
                reminder_minutes INTEGER CHECK (reminder_minutes BETWEEN 0 AND {HealthSchedule.MaximumReminderMinutes})
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<HealthEvent> ReadHealthEvents()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadHealthEvents(command);
    }

    private static IReadOnlyList<HealthEvent> ReadHealthEvents(SqliteCommand command)
    {
        command.CommandText = $"SELECT {HealthEventColumns} FROM main.{HealthEventTable} ORDER BY starts, id;";
        using var rows = command.ExecuteReader();
        var events = new List<HealthEvent>();
        while (rows.Read())
        {
            try
            {
                var item = new HealthEvent(rows.GetInt64(0), rows.GetInt64(1), rows.GetString(2), rows.GetString(3),
                    (HealthEventKind)rows.GetInt32(4), HealthSchedule.ReadKey(rows.GetString(5)), HealthSchedule.ReadKey(rows.GetString(6)),
                    rows.GetBoolean(7), rows.GetString(8), rows.GetString(9), rows.GetString(10),
                    new((HealthRepeat)rows.GetInt32(11), rows.GetInt32(12), rows.IsDBNull(13) ? null : rows.GetInt32(13),
                        rows.IsDBNull(14) ? null : HealthSchedule.ReadKey(rows.GetString(14))),
                    rows.IsDBNull(15) ? null : rows.GetInt32(15), LabResultId: null);
                ValidateScheduledEvent(item);
                events.Add(item);
            }
            catch (Exception error) when (error is FormatException or OverflowException)
            {
                throw new InvalidDataException("A health schedule entry has an invalid value.", error);
            }
        }
        return events;
    }

    internal void SaveHealthEvent(HealthEvent item)
    {
        item = item with { Title = item.Title.Trim(), Location = item.Location.Trim(), Notes = item.Notes.Trim() };
        ValidateScheduledEvent(item);
        using var db = Open();
        using var command = db.CreateCommand();
        if (item.Id == 0)
        {
            command.CommandText = $"""
                INSERT INTO {HealthEventTable} ({HealthEventColumns})
                VALUES (NULL, 1, $uid, $title, $kind, $starts, $ends, $allDay, $zone, $location, $notes,
                    $frequency, $interval, $count, $until, $reminder);
                """;
        }
        else
        {
            command.CommandText = $"""
                UPDATE {HealthEventTable}
                SET revision = revision + 1, title = $title, kind = $kind, starts = $starts, ends = $ends,
                    all_day = $allDay, zone_id = $zone, location = $location, notes = $notes, repeat_kind = $frequency,
                    repeat_interval = $interval, repeat_count = $count, repeat_until = $until, reminder_minutes = $reminder
                WHERE id = $id AND uid = $uid AND revision = $revision;
                """;
            command.Parameters.AddWithValue("$id", item.Id);
            command.Parameters.AddWithValue("$revision", item.Revision);
        }
        command.Parameters.AddWithValue("$uid", item.Uid);
        command.Parameters.AddWithValue("$title", item.Title);
        command.Parameters.AddWithValue("$kind", (int)item.Kind);
        command.Parameters.AddWithValue("$starts", HealthSchedule.Key(item.Start));
        command.Parameters.AddWithValue("$ends", HealthSchedule.Key(item.End));
        command.Parameters.AddWithValue("$allDay", item.AllDay);
        command.Parameters.AddWithValue("$zone", item.ZoneId);
        command.Parameters.AddWithValue("$location", item.Location);
        command.Parameters.AddWithValue("$notes", item.Notes);
        command.Parameters.AddWithValue("$frequency", (int)item.Repeat.Frequency);
        command.Parameters.AddWithValue("$interval", item.Repeat.Interval);
        command.Parameters.AddWithValue("$count", (object?)item.Repeat.Count ?? DBNull.Value);
        command.Parameters.AddWithValue("$until", item.Repeat.Until is DateTime until ? HealthSchedule.Key(until) : DBNull.Value);
        command.Parameters.AddWithValue("$reminder", (object?)item.ReminderMinutes ?? DBNull.Value);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("This event changed. Reopen it before saving again.");
    }

    internal void DeleteHealthEvent(HealthEvent item)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"DELETE FROM {HealthEventTable} WHERE id = $id AND uid = $uid AND revision = $revision;";
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$uid", item.Uid);
        command.Parameters.AddWithValue("$revision", item.Revision);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("This event changed. Reopen it before deleting it.");
    }

    private static void ValidateScheduledEvent(HealthEvent item)
    {
        if (item.Title.Trim().Length is < 1 or > HealthEventTitleLimit ||
            item.Location.Length > HealthEventLocationLimit || item.Notes.Length > HealthEventNotesLimit)
            throw new InvalidDataException("Check the event title, location, and notes.");
        if (item.End <= item.Start || item.End - item.Start > TimeSpan.FromDays(1))
            throw new InvalidDataException("The end must be after the start and within one day.");
        if (item.Id < 0 || (item.Id > 0 && item.Revision < 1) || !Guid.TryParseExact(item.Uid, "N", out _)
            || !Enum.IsDefined(item.Kind) || !Enum.IsDefined(item.Repeat.Frequency) ||
            item.Repeat is { Interval: < 1 or > 12 } or { Count: < 1 } ||
            item.ReminderMinutes is < 0 or > HealthSchedule.MaximumReminderMinutes ||
            string.IsNullOrWhiteSpace(item.ZoneId) || item.ZoneId.Length > 128)
            throw new InvalidDataException("A health schedule entry has an invalid value.");
    }
}
