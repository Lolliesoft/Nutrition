using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed record CalendarSyncConnection(string CalendarId, byte[]? EncryptedCredential);

public sealed partial class Store
{
    internal Dictionary<CalendarProvider, string> CalendarSyncMessages { get; } = [];

    private void CreateCalendarSyncTables() => Execute(local, """
        CREATE TABLE IF NOT EXISTS health_calendar_connections(
            provider INTEGER PRIMARY KEY, calendar_id TEXT NOT NULL, credentials BLOB);
        CREATE TABLE IF NOT EXISTS health_calendar_pending_signin(
            provider INTEGER PRIMARY KEY, credentials BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS health_calendar_links(
            local_uid TEXT PRIMARY KEY, provider INTEGER NOT NULL REFERENCES health_calendar_connections(provider) ON DELETE CASCADE,
            include_details INTEGER NOT NULL, operation_id TEXT NOT NULL UNIQUE, remote_id TEXT, baseline TEXT,
            UNIQUE(provider, remote_id));
        CREATE TABLE IF NOT EXISTS health_calendar_ignored(
            provider INTEGER NOT NULL REFERENCES health_calendar_connections(provider) ON DELETE CASCADE,
            operation_id TEXT NOT NULL, remote_id TEXT, PRIMARY KEY(provider, operation_id), UNIQUE(provider, remote_id));
        """);

    internal FileStream LockCalendarSync()
    {
        var path = Path.Combine(Path.GetDirectoryName(LocalPath)!, "health-calendar-sync.lock");
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new CalendarSyncException("Calendar sync is busy or the diary folder could not be locked. Try again."); }
    }

    internal CalendarSyncConnection? CalendarConnection(CalendarProvider provider)
    {
        using var command = Cmd(local, "SELECT calendar_id,credentials FROM health_calendar_connections WHERE provider=$p", ("$p", (int)provider));
        using var rows = command.ExecuteReader();
        return rows.Read() ? new(rows.GetString(0), rows.IsDBNull(1) ? null : rows.GetFieldValue<byte[]>(1)) : null;
    }

    internal byte[]? PendingCalendarSignIn(CalendarProvider provider)
    {
        using var command = Cmd(local, "SELECT credentials FROM health_calendar_pending_signin WHERE provider=$p", ("$p", (int)provider));
        return command.ExecuteScalar() as byte[];
    }

    internal void SavePendingCalendarSignIn(CalendarProvider provider, byte[] encryptedCredential) => Execute(local, """
        INSERT INTO health_calendar_pending_signin(provider,credentials) VALUES($p,$credentials)
        ON CONFLICT(provider) DO UPDATE SET credentials=excluded.credentials
        """, ("$p", (int)provider), ("$credentials", encryptedCredential));

    internal void ClearPendingCalendarSignIn(CalendarProvider provider) =>
        Execute(local, "DELETE FROM health_calendar_pending_signin WHERE provider=$p", ("$p", (int)provider));

    internal void SaveCalendarConnection(CalendarProvider provider, string calendarId, byte[]? encryptedCredential)
    {
        using var transaction = local.BeginTransaction();
        using var save = Cmd(local, """
            INSERT INTO health_calendar_connections(provider,calendar_id,credentials) VALUES($p,$id,$credentials)
            ON CONFLICT(provider) DO UPDATE SET credentials=excluded.credentials
            WHERE health_calendar_connections.calendar_id=excluded.calendar_id
            """, ("$p", (int)provider), ("$id", calendarId), ("$credentials", encryptedCredential));
        save.Transaction = transaction;
        if (save.ExecuteNonQuery() != 1) throw new CalendarSyncException("The saved calendar changed. Reopen Calendar sync and try again.");
        using var clear = Cmd(local, "DELETE FROM health_calendar_pending_signin WHERE provider=$p", ("$p", (int)provider));
        clear.Transaction = transaction;
        clear.ExecuteNonQuery();
        transaction.Commit();
    }

    internal void ForgetCalendarConnection(CalendarProvider provider) =>
        Execute(local, "DELETE FROM health_calendar_connections WHERE provider=$p", ("$p", (int)provider));

    internal CalendarProvider? LinkedCalendar(string uid)
    {
        using var command = Cmd(local, "SELECT provider FROM health_calendar_links WHERE local_uid=$uid", ("$uid", uid));
        return command.ExecuteScalar() is long provider ? (CalendarProvider)provider : null;
    }

    internal void QueueCalendarEvent(CalendarProvider provider, HealthEvent item, bool includeDetails)
    {
        var link = CalendarSyncLink.New(item.Uid, includeDetails);
        if (Execute(local, """
            INSERT INTO health_calendar_links(local_uid,provider,include_details,operation_id)
            SELECT uid,$p,$details,$operation FROM health_events WHERE uid=$uid AND revision=$revision AND repeat_kind=0
            ON CONFLICT(local_uid) DO NOTHING
            """, ("$p", (int)provider), ("$uid", item.Uid), ("$revision", item.Revision), ("$details", includeDetails), ("$operation", link.OperationId)) != 1)
            throw new CalendarSyncException("The event changed or is already linked. Reopen it before sharing.");
    }

    internal void StopCalendarEvent(CalendarProvider provider, string uid)
    {
        using var transaction = local.BeginTransaction();
        using var ignore = Cmd(local, """
            INSERT OR IGNORE INTO health_calendar_ignored(provider,operation_id,remote_id)
            SELECT provider,operation_id,remote_id FROM health_calendar_links
            WHERE provider=$p AND local_uid=$uid AND (remote_id IS NOT NULL OR baseline IS NOT NULL)
            """, ("$p", (int)provider), ("$uid", uid));
        ignore.Transaction = transaction;
        ignore.ExecuteNonQuery();
        DeleteCalendarLink(provider, uid, transaction);
        transaction.Commit();
    }

    private void DeleteCalendarLink(CalendarProvider provider, string uid, SqliteTransaction transaction)
    {
        using var command = Cmd(local, "DELETE FROM health_calendar_links WHERE provider=$p AND local_uid=$uid", ("$p", (int)provider), ("$uid", uid));
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

    internal ICalendarSyncSchedule CalendarSchedule(CalendarProvider provider) => new CalendarScheduleStore(this, provider);

    private sealed class CalendarScheduleStore(Store store, CalendarProvider provider) : ICalendarSyncSchedule
    {
        public IReadOnlyList<HealthEvent> Events() => store.HealthEvents();

        public IReadOnlyList<CalendarSyncLink> Links()
        {
            using var command = Cmd(store.local, """
                SELECT local_uid,include_details,operation_id,remote_id,baseline FROM health_calendar_links WHERE provider=$p
                ORDER BY local_uid
                """, ("$p", (int)provider));
            using var rows = command.ExecuteReader();
            var items = new List<CalendarSyncLink>();
            while (rows.Read())
                items.Add(new(rows.GetString(0), rows.GetBoolean(1), rows.GetString(2), rows.IsDBNull(3) ? null : rows.GetString(3),
                    rows.IsDBNull(4) ? null : JsonSerializer.Deserialize<CalendarFields>(rows.GetString(4))));
            return items;
        }

        public bool IsIgnored(CloudCalendarEvent item)
        {
            using var command = Cmd(store.local, """
                SELECT 1 FROM health_calendar_ignored WHERE provider=$p AND (remote_id=$id OR operation_id=$operation) LIMIT 1
                """, ("$p", (int)provider), ("$id", item.Id), ("$operation", item.OperationId));
            return command.ExecuteScalar() is not null;
        }

        public void ApplyRemote(CalendarSyncLink link, HealthEvent? original, HealthEvent? updated)
        {
            using var transaction = store.local.BeginTransaction();
            if (updated is null)
            {
                if (original is not null) store.RemoveHealthEventInTransaction(original, transaction);
                store.DeleteCalendarLink(provider, link.LocalUid, transaction);
            }
            else
            {
                store.SaveHealthEventInTransaction(updated, original, transaction);
                PutLink(link, transaction);
            }
            transaction.Commit();
        }

        public void PutLink(CalendarSyncLink link) => PutLink(link, null);

        private void PutLink(CalendarSyncLink link, SqliteTransaction? transaction)
        {
            using var command = Cmd(store.local, """
                INSERT INTO health_calendar_links(local_uid,provider,include_details,operation_id,remote_id,baseline)
                VALUES($uid,$p,$details,$operation,$id,$baseline)
                ON CONFLICT(local_uid) DO UPDATE SET operation_id=excluded.operation_id,remote_id=excluded.remote_id,baseline=excluded.baseline
                WHERE health_calendar_links.provider=excluded.provider
                """, ("$uid", link.LocalUid), ("$p", (int)provider), ("$details", link.IncludeDetails), ("$operation", link.OperationId),
                ("$id", link.RemoteId), ("$baseline", link.Baseline is null ? null : JsonSerializer.Serialize(link.Baseline)));
            command.Transaction = transaction;
            if (command.ExecuteNonQuery() != 1) throw new CalendarSyncException("The event is linked to a different calendar.");
        }

        public void RemoveLink(string localUid) => Execute(store.local,
            "DELETE FROM health_calendar_links WHERE provider=$p AND local_uid=$uid", ("$p", (int)provider), ("$uid", localUid));
    }
}
