using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

public sealed partial class Store
{
    private void CreateHealthScheduleTables() => Execute(local, """
        CREATE TABLE IF NOT EXISTS health_events(
            id INTEGER PRIMARY KEY, revision INTEGER NOT NULL DEFAULT 1, uid TEXT NOT NULL UNIQUE,
            title TEXT NOT NULL, kind INTEGER NOT NULL, start_key TEXT NOT NULL, end_key TEXT NOT NULL, all_day INTEGER NOT NULL,
            zone_id TEXT NOT NULL, location TEXT NOT NULL, notes TEXT NOT NULL, repeat_kind INTEGER NOT NULL, repeat_interval INTEGER NOT NULL,
            repeat_count INTEGER, repeat_until TEXT, reminder_minutes INTEGER,
            lab_result_id INTEGER REFERENCES lab_results(id) ON DELETE SET NULL);
        CREATE TABLE IF NOT EXISTS health_event_reminders(
            event_id INTEGER NOT NULL REFERENCES health_events(id) ON DELETE CASCADE, occurrence_key TEXT NOT NULL,
            dismissed INTEGER NOT NULL, snoozed_utc TEXT, PRIMARY KEY(event_id,occurrence_key));
        """);

    internal List<HealthEvent> HealthEvents()
    {
        using var command = Cmd(local, """
            SELECT id,revision,uid,title,kind,start_key,end_key,all_day,zone_id,location,notes,
                   repeat_kind,repeat_interval,repeat_count,repeat_until,reminder_minutes,lab_result_id
            FROM health_events ORDER BY start_key,id
            """);
        using var rows = command.ExecuteReader();
        var events = new List<HealthEvent>();
        while (rows.Read())
            events.Add(new(rows.GetInt64(0), rows.GetInt64(1), rows.GetString(2), rows.GetString(3), (HealthEventKind)rows.GetInt32(4),
                HealthSchedule.ReadKey(rows.GetString(5)), HealthSchedule.ReadKey(rows.GetString(6)), rows.GetBoolean(7),
                rows.GetString(8), rows.GetString(9), rows.GetString(10), new((HealthRepeat)rows.GetInt32(11), rows.GetInt32(12),
                    rows.IsDBNull(13) ? null : rows.GetInt32(13), rows.IsDBNull(14) ? null : HealthSchedule.ReadKey(rows.GetString(14))),
                rows.IsDBNull(15) ? null : rows.GetInt32(15), rows.IsDBNull(16) ? null : rows.GetInt64(16)));
        return events;
    }

    private static HealthEvent ValidateHealthEvent(HealthEvent item)
    {
        var result = item with { Title = item.Title.Trim(), Location = item.Location.Trim(), Notes = item.Notes.Trim() };
        if (result.Title.Length == 0) throw new ArgumentException("Enter a title.");
        if (result.End < result.Start || result.AllDay && result.End == result.Start)
            throw new ArgumentException("Choose an end on or after the start.");
        if (result.AllDay && (result.Start.TimeOfDay != TimeSpan.Zero || result.End.TimeOfDay != TimeSpan.Zero))
            throw new ArgumentException("Choose dates for the all-day event.");
        var zone = HealthSchedule.Zone(result.ZoneId, TimeZoneInfo.Local);
        if (zone is null || HealthSchedule.Moment(result.Start, zone) is not DateTimeOffset start ||
            HealthSchedule.Moment(result.End, zone) is not DateTimeOffset end || end < start)
            throw new ArgumentException("Choose valid start and end times for this time zone.");
        if (result.Repeat.Interval < 1 || result.Repeat.Count is < 1 || result.Repeat.Until < result.Start)
            throw new ArgumentException("Check the repeat interval and end date.");
        if (result.ReminderMinutes is < 0 or > HealthSchedule.MaximumReminderMinutes)
            throw new ArgumentException("Enter a reminder from 0 to 43,200 minutes before the event.");
        return result;
    }

    internal long SaveHealthEvent(HealthEvent item, HealthEvent? original = null)
    {
        using var transaction = local.BeginTransaction();
        var id = SaveHealthEventInTransaction(item, original, transaction);
        transaction.Commit();
        return id;
    }

    private long SaveHealthEventInTransaction(HealthEvent item, HealthEvent? original, SqliteTransaction transaction)
    {
        var clean = ValidateHealthEvent(item);
        if (original is null)
        {
            using var insert = InsertHealthEvent(clean, transaction, seriesUid: null, ignoreDuplicate: false);
            return (long)insert.ExecuteScalar()!;
        }

        if (clean.Repeat.Frequency != HealthRepeat.None && original.Repeat.Frequency == HealthRepeat.None)
        {
            using var linked = Cmd(local, "SELECT 1 FROM health_calendar_links WHERE local_uid=$uid", ("$uid", original.Uid));
            linked.Transaction = transaction;
            if (linked.ExecuteScalar() is not null)
                throw new ArgumentException("Stop syncing the appointment before setting a repeat rule.");
        }

        using var update = Cmd(local, """
            UPDATE health_events
            SET revision=revision+1,title=$title,kind=$kind,start_key=$start,end_key=$end,all_day=$allDay,zone_id=$zone,
                location=$location,notes=$notes,repeat_kind=$repeat,repeat_interval=$interval,repeat_count=$count,repeat_until=$until,
                reminder_minutes=$reminder,lab_result_id=$lab
            WHERE id=$id AND revision=$revision AND uid=$originalUid
            """, [.. HealthEventValues(clean), ("$id", original.Id), ("$revision", original.Revision), ("$originalUid", original.Uid)]);
        update.Transaction = transaction;
        if (update.ExecuteNonQuery() != 1) throw new InvalidOperationException("This event changed. Reopen it before saving.");
        if ((clean.Start, clean.AllDay, clean.ZoneId, clean.Repeat, clean.ReminderMinutes) !=
            (original.Start, original.AllDay, original.ZoneId, original.Repeat, original.ReminderMinutes))
        {
            using var reset = Cmd(local, "DELETE FROM health_event_reminders WHERE event_id=$id", ("$id", original.Id));
            reset.Transaction = transaction;
            reset.ExecuteNonQuery();
        }
        return original.Id;
    }

    internal int ImportHealthEvents(IReadOnlyList<CalendarImportEvent> items)
    {
        var events = items.Select(item => item with { Event = ValidateHealthEvent(item.Event) }).ToArray();
        using var transaction = local.BeginTransaction();
        int inserted = 0;
        foreach (var item in events)
        {
            using var command = InsertHealthEvent(item.Event, transaction, item.SeriesUid, ignoreDuplicate: true);
            if (command.ExecuteScalar() is long) inserted++;
        }
        transaction.Commit();
        return inserted;
    }

    private SqliteCommand InsertHealthEvent(HealthEvent item, SqliteTransaction transaction, string? seriesUid, bool ignoreDuplicate)
    {
        string conflict = ignoreDuplicate ? "ON CONFLICT(uid) DO NOTHING" : "";
        var command = Cmd(local, $"""
            INSERT INTO health_events(uid,title,kind,start_key,end_key,all_day,zone_id,location,notes,repeat_kind,
                                      repeat_interval,repeat_count,repeat_until,reminder_minutes,lab_result_id)
            SELECT $uid,$title,$kind,$start,$end,$allDay,$zone,$location,$notes,$repeat,$interval,$count,$until,$reminder,$lab
            WHERE $series IS NULL OR NOT EXISTS(SELECT 1 FROM health_events WHERE uid=$series)
            {conflict} RETURNING id
            """, [.. HealthEventValues(item), ("$series", seriesUid)]);
        command.Transaction = transaction;
        return command;
    }

    private static (string, object?)[] HealthEventValues(HealthEvent item) =>
    [
        ("$uid", item.Uid), ("$title", item.Title), ("$kind", (int)item.Kind), ("$start", HealthSchedule.Key(item.Start)),
        ("$end", HealthSchedule.Key(item.End)), ("$allDay", item.AllDay), ("$zone", item.ZoneId), ("$location", item.Location),
        ("$notes", item.Notes), ("$repeat", (int)item.Repeat.Frequency), ("$interval", item.Repeat.Interval),
        ("$count", item.Repeat.Count), ("$until", item.Repeat.Until is DateTime until ? HealthSchedule.Key(until) : null),
        ("$reminder", item.ReminderMinutes), ("$lab", item.LabResultId)
    ];

    internal void RemoveHealthEvent(HealthEvent item)
    {
        using var transaction = local.BeginTransaction();
        RemoveHealthEventInTransaction(item, transaction);
        transaction.Commit();
    }

    private void RemoveHealthEventInTransaction(HealthEvent item, SqliteTransaction transaction)
    {
        using var delete = Cmd(local, "DELETE FROM health_events WHERE id=$id AND revision=$revision AND uid=$uid",
            ("$id", item.Id), ("$revision", item.Revision), ("$uid", item.Uid));
        delete.Transaction = transaction;
        if (delete.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("This event changed or was removed. Refresh the schedule.");
    }

    internal List<HealthReminderState> HealthReminderStates(DateOnly firstDate)
    {
        using var command = Cmd(local, """
            SELECT event_id,occurrence_key,dismissed,snoozed_utc FROM health_event_reminders WHERE occurrence_key >= $first
            """, ("$first", HealthSchedule.Key(firstDate.ToDateTime(TimeOnly.MinValue))));
        using var rows = command.ExecuteReader();
        var states = new List<HealthReminderState>();
        while (rows.Read())
            states.Add(new(rows.GetInt64(0), rows.GetString(1), rows.GetBoolean(2),
                rows.IsDBNull(3) ? null : new DateTimeOffset(HealthSchedule.ReadKey(rows.GetString(3)), TimeSpan.Zero)));
        return states;
    }

    internal HealthOccurrence[] DueHealthReminders(DateTimeOffset now, TimeZoneInfo local)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, local).DateTime);
        var first = HealthSchedule.MoveDate(date, -HealthSchedule.ReminderHistoryDays - 2);
        return HealthSchedule.Due(HealthEvents(), HealthReminderStates(first), now, local);
    }

    internal void SetHealthReminder(HealthOccurrence occurrence, bool dismissed, DateTimeOffset? snoozedUntil)
    {
        Execute(local, """
            INSERT INTO health_event_reminders(event_id,occurrence_key,dismissed,snoozed_utc)
            SELECT id,$occurrence,$dismissed,$snoozed FROM health_events WHERE id=$id AND revision=$revision AND uid=$uid
            ON CONFLICT(event_id,occurrence_key) DO UPDATE SET dismissed=excluded.dismissed,snoozed_utc=excluded.snoozed_utc
            WHERE health_event_reminders.dismissed=0
            """, ("$occurrence", occurrence.Key), ("$dismissed", dismissed),
            ("$snoozed", snoozedUntil is DateTimeOffset until ? HealthSchedule.Key(until.UtcDateTime) : null),
            ("$id", occurrence.Event.Id), ("$revision", occurrence.Event.Revision), ("$uid", occurrence.Event.Uid));
    }
}
