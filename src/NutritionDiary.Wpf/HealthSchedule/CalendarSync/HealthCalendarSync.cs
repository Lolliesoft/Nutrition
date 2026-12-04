namespace NutritionDiary.Wpf;

internal enum CalendarProvider { Google, Outlook }

internal sealed record CalendarFields(string Title, string Location, bool AllDay, DateTime Start, DateTime End)
{
    internal const string PrivateTitle = "Health appointment";

    internal CalendarFields WithPrivacy(bool includeDetails) => includeDetails ? this : this with { Title = PrivateTitle, Location = "" };

    internal static CalendarFields? FromHealthEvent(HealthEvent item, TimeZoneInfo local)
    {
        if (item.Repeat.Frequency != HealthRepeat.None) return null;
        if (item.AllDay) return new(item.Title, item.Location, true, item.Start.Date, item.End.Date);
        var zone = HealthSchedule.Zone(item.ZoneId, local);
        if (zone is null || HealthSchedule.Moment(item.Start, zone) is not { } start ||
            HealthSchedule.Moment(item.End, zone) is not { } end) return null;
        return new(item.Title, item.Location, false, start.UtcDateTime, end.UtcDateTime);
    }

    internal HealthEvent ToHealthEvent(string uid, HealthEvent? original, bool includeDetails, TimeZoneInfo local)
    {
        var result = original ?? new(0, 0, uid, Title, HealthEventKind.Other, Start, End, AllDay, "", Location, "",
            HealthRepeatRule.Once, null, null);
        if (includeDetails) result = result with { Title = Title, Location = Location };
        if (original is not null && FromHealthEvent(result, local) is { } current &&
            (current.AllDay, current.Start, current.End) == (AllDay, Start, End))
            return result;
        if (AllDay) return result with { AllDay = true, Start = Start.Date, End = End.Date, ZoneId = "" };

        var zone = HealthSchedule.Zone(original?.ZoneId ?? "", local) ?? local;
        var start = TimeZoneInfo.ConvertTimeFromUtc(Start, zone);
        var end = TimeZoneInfo.ConvertTimeFromUtc(End, zone);
        if (end >= start && HealthSchedule.Moment(start, zone)?.UtcDateTime == Start && HealthSchedule.Moment(end, zone)?.UtcDateTime == End)
            return result with { AllDay = false, Start = start, End = end, ZoneId = original?.ZoneId ?? zone.Id };
        // An ambiguous wall clock must still identify the same instant after it is stored locally.
        return result with { AllDay = false, Start = Start, End = End, ZoneId = "UTC" };
    }
}

internal sealed record CloudCalendarEvent(string Id, CalendarFields? Fields, string? Version = null,
    string? OperationId = null, bool Removed = false);

internal sealed record CalendarSyncLink(string LocalUid, bool IncludeDetails, string OperationId,
    string? RemoteId = null, CalendarFields? Baseline = null)
{
    internal static CalendarSyncLink New(string uid, bool includeDetails) => new(uid, includeDetails, Guid.NewGuid().ToString("N"));
}

internal interface IHealthCalendarApi
{
    Task<IReadOnlyList<CloudCalendarEvent>> ListEventsAsync(CancellationToken cancel);
    Task<CloudCalendarEvent?> GetEventAsync(string id, CancellationToken cancel);
    Task<CloudCalendarEvent> CreateEventAsync(string operationId, CalendarFields fields, CancellationToken cancel);
    Task UpdateEventAsync(CloudCalendarEvent current, CalendarFields desired, bool includeDetails, CancellationToken cancel);
    Task DeleteEventAsync(CloudCalendarEvent current, CancellationToken cancel);
}

internal interface ICalendarSyncSchedule
{
    IReadOnlyList<HealthEvent> Events();
    IReadOnlyList<CalendarSyncLink> Links();
    bool IsIgnored(CloudCalendarEvent item);
    void PutLink(CalendarSyncLink link);
    void RemoveLink(string localUid);
    void ApplyRemote(CalendarSyncLink link, HealthEvent? original, HealthEvent? updated);
}

internal sealed class CalendarSyncException(string message) : Exception(message);
internal sealed class CalendarChangedException : Exception;
internal sealed class CalendarEventRejectedException : Exception;

internal enum CalendarSyncChoice { Later, UseLocal, UseRemote }

internal sealed record CalendarSyncConflict(HealthEvent? Local, CalendarFields? Remote, string Reason);
internal sealed record CalendarSyncResult(int Sent, int Received, int Removed, int Skipped, int Deferred);

internal sealed class HealthCalendarSync(ICalendarSyncSchedule schedule, IHealthCalendarApi calendar, TimeZoneInfo localZone)
{
    private int sent, received, removed, skipped, deferred;

    internal async Task<CalendarSyncResult> RunAsync(Func<CalendarSyncConflict, CalendarSyncChoice> resolve, CancellationToken cancel)
    {
        sent = received = removed = skipped = deferred = 0;
        // Complete the remote snapshot before making any changes. A failed page cannot look like a deletion.
        var listed = (await calendar.ListEventsAsync(cancel)).ToDictionary(item => item.Id, StringComparer.Ordinal);
        var byOperation = listed.Values.Where(item => !item.Removed && item.OperationId is not null)
            .ToLookup(item => item.OperationId!, StringComparer.Ordinal);
        var localEvents = schedule.Events().ToDictionary(item => item.Uid, StringComparer.Ordinal);

        foreach (var link in schedule.Links())
        {
            cancel.ThrowIfCancellationRequested();
            localEvents.TryGetValue(link.LocalUid, out var local);
            try
            {
                var remote = await FindLinkedAsync(link, listed, byOperation, cancel);
                await SyncLinkedAsync(link, local, remote, resolve, cancel);
            }
            catch (CalendarChangedException) { deferred++; }
            catch (CalendarEventRejectedException) { skipped++; }
        }

        foreach (var remote in listed.Values)
        {
            cancel.ThrowIfCancellationRequested();
            if (remote.Removed || schedule.IsIgnored(remote)) continue;
            if (remote.Fields is null) { skipped++; continue; }
            string uid = Guid.NewGuid().ToString("N") + "@caloriecontext.local";
            var link = CalendarSyncLink.New(uid, includeDetails: true) with { RemoteId = remote.Id };
            Pull(link, null, remote.Fields);
        }

        return new(sent, received, removed, skipped, deferred);
    }

    private async Task<CloudCalendarEvent?> FindLinkedAsync(CalendarSyncLink link, Dictionary<string, CloudCalendarEvent> listed,
        ILookup<string, CloudCalendarEvent> byOperation, CancellationToken cancel)
    {
        if (link.RemoteId is { } id)
        {
            if (listed.Remove(id, out var item) && !item.Removed) return item;
            // Require a confirmed removal. An event absent from this calendar's listing may be moving between calendars.
            if (await calendar.GetEventAsync(id, cancel) is not null) throw new CalendarChangedException();
            return null;
        }
        var matches = byOperation[link.OperationId].ToArray();
        if (matches.Length > 1) throw new CalendarSyncException("The calendar returned multiple copies of a pending event.");
        var recovered = matches.SingleOrDefault();
        if (recovered is not null) listed.Remove(recovered.Id);
        return recovered;
    }

    private async Task SyncLinkedAsync(CalendarSyncLink link, HealthEvent? local, CloudCalendarEvent? remote,
        Func<CalendarSyncConflict, CalendarSyncChoice> resolve, CancellationToken cancel)
    {
        var localFields = local is null ? null : CalendarFields.FromHealthEvent(local, localZone)?.WithPrivacy(link.IncludeDetails);
        if (local is not null && localFields is null || remote is { Fields: null }) { skipped++; return; }

        if (link.RemoteId is null && remote is not null)
        {
            // Recover a successful create after a timeout or a crash before the local link was saved.
            link = link with { RemoteId = remote.Id };
            schedule.PutLink(link);
        }
        if (link.RemoteId is null)
        {
            if (localFields is not null) await SendNewAsync(link, localFields, cancel);
            else if (link.Baseline is null) schedule.RemoveLink(link.LocalUid);
            return;
        }

        var remoteFields = remote?.Fields?.WithPrivacy(link.IncludeDetails);
        if (localFields == remoteFields)
        {
            if (localFields is null) schedule.RemoveLink(link.LocalUid);
            else if (localFields != link.Baseline) schedule.PutLink(link with { Baseline = localFields });
            return;
        }

        bool localChanged = localFields != link.Baseline;
        bool remoteChanged = remoteFields != link.Baseline;
        bool protectPrivateDetails = remote is null && local is not null &&
            (local.Notes.Length != 0 || local.LabResultId.HasValue || local.ReminderMinutes.HasValue || !link.IncludeDetails);
        CalendarSyncChoice choice;
        if (protectPrivateDetails || localChanged && remoteChanged)
        {
            choice = resolve(new(local, remoteFields, protectPrivateDetails
                ? "The online event was removed. Its CalorieContext entry has local details."
                : "The event changed in both calendars."));
            cancel.ThrowIfCancellationRequested();
        }
        else choice = localChanged ? CalendarSyncChoice.UseLocal : CalendarSyncChoice.UseRemote;

        switch (choice)
        {
            case CalendarSyncChoice.Later:
                deferred++;
                return;
            case CalendarSyncChoice.UseRemote:
                Pull(link, local, remoteFields);
                return;
            case CalendarSyncChoice.UseLocal when remote is null && localFields is not null:
                var replacement = CalendarSyncLink.New(link.LocalUid, link.IncludeDetails);
                await SendNewAsync(replacement, localFields, cancel);
                return;
            case CalendarSyncChoice.UseLocal when remote is not null && localFields is null:
                await calendar.DeleteEventAsync(remote, cancel);
                schedule.RemoveLink(link.LocalUid);
                removed++;
                return;
            case CalendarSyncChoice.UseLocal when remote is not null && localFields is not null:
                await calendar.UpdateEventAsync(remote, localFields, link.IncludeDetails, cancel);
                schedule.PutLink(link with { Baseline = localFields });
                sent++;
                return;
        }
    }

    private async Task SendNewAsync(CalendarSyncLink link, CalendarFields desired, CancellationToken cancel)
    {
        var pending = link.Baseline ?? desired;
        if (link.Baseline is null) schedule.PutLink(link with { Baseline = pending });
        CloudCalendarEvent created;
        try { created = await calendar.CreateEventAsync(link.OperationId, pending, cancel); }
        catch (CalendarEventRejectedException)
        {
            // A definitive rejection allows a corrected payload to use the same operation ID.
            schedule.PutLink(link with { Baseline = null });
            throw;
        }
        schedule.PutLink(link with { RemoteId = created.Id, Baseline = pending });
        sent++;
        if (pending == desired || created.Fields?.WithPrivacy(link.IncludeDetails) != pending) return;
        await calendar.UpdateEventAsync(created, desired, link.IncludeDetails, cancel);
        schedule.PutLink(link with { RemoteId = created.Id, Baseline = desired });
    }

    private void Pull(CalendarSyncLink link, HealthEvent? local, CalendarFields? remote)
    {
        if (remote is null)
        {
            schedule.ApplyRemote(link, local, null);
            removed++;
            return;
        }
        schedule.ApplyRemote(link with { Baseline = remote }, local, remote.ToHealthEvent(link.LocalUid, local, link.IncludeDetails, localZone));
        received++;
    }
}
