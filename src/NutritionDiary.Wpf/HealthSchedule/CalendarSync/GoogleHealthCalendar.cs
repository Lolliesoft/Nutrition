using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace NutritionDiary.Wpf;

internal sealed class GoogleHealthCalendar(HttpClient http, string token, string calendarId)
    : HealthCalendarApi(http, token, calendarId, new("https://www.googleapis.com"))
{
    // Previously shared events carry this private operation property.
    private const string EventFields = "id,etag,status,eventType,recurrence,recurringEventId,attendees,attendeesOmitted,conferenceData,summary,location,start,end,extendedProperties/private/caloriesoftOperation";
    internal const string Scope = "https://www.googleapis.com/auth/calendar.app.created";
    protected override string SelectedFields => "fields=" + Uri.EscapeDataString(EventFields);
    protected override string CreatePath => "/calendar/v3/calendars";
    protected override string CalendarPath => CreatePath + "/" + Uri.EscapeDataString(CalendarId);
    protected override object NewCalendarBody(string name) => new { summary = name };

    protected override async Task<string?> ExplainForbiddenAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        try
        {
            using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
            var error = Property(result.RootElement, "error");
            if (HasReason(error, "details", "SERVICE_DISABLED") || HasReason(error, "errors", "accessNotConfigured"))
                return "The Google Calendar API is disabled in the Cloud project for this client. Enable the API in that project, then retry from Calendar sync.";
            if (HasReason(error, "details", "ACCESS_TOKEN_SCOPE_INSUFFICIENT") || HasReason(error, "errors", "insufficientPermissions"))
                return "Google Calendar permission is missing. Choose Sign in again and approve access to calendars created by CalorieContext.";
        }
        catch (JsonException) { }
        return null;
    }

    private static bool HasReason(JsonElement error, string property, string reason) =>
        Property(error, property) is { ValueKind: JsonValueKind.Array } list && list.EnumerateArray().Any(item => Value(item, "reason") == reason);

    public override async Task<IReadOnlyList<CloudCalendarEvent>> ListEventsAsync(CancellationToken cancel)
    {
        const string collectionFields = "kind,accessRole,nextPageToken,items(" + EventFields + ")";
        string query = "?maxResults=250&singleEvents=false&showDeleted=false&fields=" + Uri.EscapeDataString(collectionFields);
        var result = new List<CloudCalendarEvent>();
        var pages = new HashSet<string>(StringComparer.Ordinal);
        string? page = null;
        do
        {
            var data = await SendAsync(HttpMethod.Get, EventsPath + query +
                (page is null ? "" : "&pageToken=" + Uri.EscapeDataString(page)), cancel);
            if (Value(data, "kind") != "calendar#events") throw InvalidResponse();
            if (Value(data, "accessRole") is not ("owner" or "writer"))
                throw new CalendarSyncException("Google Calendar did not grant write access to the dedicated calendar.");
            var items = Property(data, "items");
            if (items.ValueKind == JsonValueKind.Array) result.AddRange(items.EnumerateArray().Select(ReadEvent));
            else if (items.ValueKind != JsonValueKind.Undefined) throw InvalidResponse();
            page = Value(data, "nextPageToken");
            if (page is not null && !pages.Add(page)) throw InvalidResponse();
        } while (page is not null);
        return result;
    }

    protected override CloudCalendarEvent ReadEvent(JsonElement data)
    {
        string id = Required(data, "id");
        var version = Value(data, "etag");
        var operation = Value(Property(Property(data, "extendedProperties"), "private"), "caloriesoftOperation");
        if (Value(data, "status") == "cancelled") return new(id, null, version, operation, Removed: true);
        if (Value(data, "eventType") is not (null or "default") || HasValue(data, "recurringEventId") || HasArrayItems(data, "recurrence") ||
            HasArrayItems(data, "attendees") || IsTrue(data, "attendeesOmitted") || HasValue(data, "conferenceData"))
            return new(id, null, version, operation);

        var start = Property(data, "start");
        var end = Property(data, "end");
        CalendarFields? fields = null;
        if (DateTime.TryParseExact(Value(start, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var firstDay) &&
            DateTime.TryParseExact(Value(end, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var lastDay))
            fields = BuildFields(Value(data, "summary"), Value(data, "location"), true, firstDay, lastDay);
        else if (TryReadTime(start, out var startAt) && TryReadTime(end, out var endAt))
            fields = BuildFields(Value(data, "summary"), Value(data, "location"), false, startAt, endAt);
        return new(id, fields, version, operation);
    }

    private static bool TryReadTime(JsonElement obj, out DateTime utc)
    {
        utc = default;
        if (Value(obj, "dateTime") is not { Length: > 10 } time) return false;
        if (time.EndsWith('Z') || time.AsSpan(10).IndexOfAny('+', '-') >= 0)
        {
            if (!DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var offset)) return false;
            utc = offset.UtcDateTime;
            return true;
        }
        if (Value(obj, "timeZone") is not { Length: > 0 } zoneId ||
            HealthSchedule.Zone(zoneId, TimeZoneInfo.Utc) is not { } zone ||
            !DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock) ||
            HealthSchedule.Moment(clock, zone) is not { } moment) return false;
        utc = moment.UtcDateTime;
        return true;
    }

    protected override object NewEventBody(CalendarFields fields, string operationId) => new
    {
        id = operationId, summary = fields.Title, location = fields.Location, visibility = "private",
        start = DateBody(fields.Start, fields.AllDay), end = DateBody(fields.End, fields.AllDay),
        extendedProperties = new { @private = new { caloriesoftOperation = operationId } }
    };

    protected override object ChangedEventBody(CalendarFields fields, CalendarFields previous, bool includeDetails)
    {
        var body = new Dictionary<string, object>();
        if (includeDetails && fields.Title != previous.Title) body["summary"] = fields.Title;
        if (includeDetails && fields.Location != previous.Location) body["location"] = fields.Location;
        if ((fields.AllDay, fields.Start, fields.End) != (previous.AllDay, previous.Start, previous.End))
        {
            body["start"] = UpdatedDateBody(fields.Start, fields.AllDay, previous.AllDay);
            body["end"] = UpdatedDateBody(fields.End, fields.AllDay, previous.AllDay);
        }
        return body;
    }

    private static object DateBody(DateTime time, bool allDay) => allDay
        ? new { date = Day(time) } : new { dateTime = Clock(time) + "Z" };

    private static object UpdatedDateBody(DateTime time, bool allDay, bool wasAllDay)
    {
        if (allDay == wasAllDay) return DateBody(time, allDay);
        return allDay ? new { date = Day(time), dateTime = (string?)null, timeZone = (string?)null }
            : new { date = (string?)null, dateTime = Clock(time) + "Z" };
    }
}
