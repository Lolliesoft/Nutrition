using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace NutritionDiary.Wpf;

internal sealed class OutlookHealthCalendar(HttpClient http, string token, string calendarId)
    : HealthCalendarApi(http, token, calendarId, new("https://graph.microsoft.com"))
{
    private const string EventFields = "id,changeKey,transactionId,type,isAllDay,isCancelled,isOrganizer,isOnlineMeeting,attendees,locations,subject,location,start,end,originalStartTimeZone,originalEndTimeZone";
    internal const string Scope = "https://graph.microsoft.com/Calendars.ReadWrite";
    protected override string SelectedFields => "$select=" + EventFields;
    protected override string CreatePath => "/v1.0/me/calendars";
    protected override string CalendarPath => CreatePath + "/" + Uri.EscapeDataString(CalendarId);
    protected override string Prefer => "outlook.timezone=\"UTC\", IdType=\"ImmutableId\"";
    protected override object NewCalendarBody(string name) => new { name };

    public override async Task<IReadOnlyList<CloudCalendarEvent>> ListEventsAsync(CancellationToken cancel)
    {
        string? next = EventsPath + "?$top=100&" + SelectedFields;
        var result = new List<CloudCalendarEvent>();
        var pages = new HashSet<string>(StringComparer.Ordinal);
        while (next is not null)
        {
            if (!pages.Add(next)) throw InvalidResponse();
            var data = await SendAsync(HttpMethod.Get, next, cancel);
            var entries = Property(data, "value");
            if (entries.ValueKind != JsonValueKind.Array) throw InvalidResponse();
            result.AddRange(entries.EnumerateArray().Select(ReadEvent));
            next = Value(data, "@odata.nextLink");
        }
        return result;
    }

    protected override CloudCalendarEvent ReadEvent(JsonElement data)
    {
        string id = Required(data, "id");
        string? version = Value(data, "@odata.etag");
        if (version is null && Value(data, "changeKey") is { Length: > 0 } key) version = $"W/\"{key}\"";
        var operation = Value(data, "transactionId");
        if (IsTrue(data, "isCancelled")) return new(id, null, version, operation, Removed: true);
        if (Value(data, "type") != "singleInstance" || IsFalse(data, "isOrganizer") || IsTrue(data, "isOnlineMeeting") ||
            HasArrayItems(data, "attendees") || HasArrayItems(data, "locations", 2)) return new(id, null, version, operation);

        bool allDay = IsTrue(data, "isAllDay");
        var start = ReadTime(Property(data, "start"), allDay, Value(data, "originalStartTimeZone"));
        var end = ReadTime(Property(data, "end"), allDay, Value(data, "originalEndTimeZone"));
        var fields = start.HasValue && end.HasValue
            ? BuildFields(Value(data, "subject"), Value(Property(data, "location"), "displayName"), allDay, start.Value, end.Value)
            : null;
        return new(id, fields, version, operation);
    }

    private static DateTime? ReadTime(JsonElement obj, bool allDay, string? originalZone)
    {
        if (!DateTime.TryParseExact(Value(obj, "dateTime"), ["yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock)) return null;
        if (allDay && clock.TimeOfDay == TimeSpan.Zero) return clock.Date;
        if (Value(obj, "timeZone") is not { Length: > 0 } zoneId || HealthSchedule.Zone(zoneId, TimeZoneInfo.Utc) is not { } zone ||
            HealthSchedule.Moment(clock, zone) is not { } moment) return null;
        if (!allDay) return moment.UtcDateTime;
        if (originalZone is not { Length: > 0 } original || HealthSchedule.Zone(original, TimeZoneInfo.Utc) is not { } dateZone) return null;
        var dateClock = TimeZoneInfo.ConvertTime(moment, dateZone).DateTime;
        return dateClock.TimeOfDay == TimeSpan.Zero ? dateClock.Date : null;
    }

    protected override object NewEventBody(CalendarFields fields, string operationId) => new
    {
        transactionId = operationId, subject = fields.Title, location = new { displayName = fields.Location }, sensitivity = "private",
        isAllDay = fields.AllDay, start = DateBody(fields.Start), end = DateBody(fields.End)
    };

    protected override object ChangedEventBody(CalendarFields fields, CalendarFields previous, bool includeDetails)
    {
        var body = new Dictionary<string, object>();
        if (includeDetails && fields.Title != previous.Title) body["subject"] = fields.Title;
        if (includeDetails && fields.Location != previous.Location) body["location"] = new { displayName = fields.Location };
        if ((fields.AllDay, fields.Start, fields.End) != (previous.AllDay, previous.Start, previous.End))
        {
            body["isAllDay"] = fields.AllDay;
            body["start"] = DateBody(fields.Start);
            body["end"] = DateBody(fields.End);
        }
        return body;
    }

    private static object DateBody(DateTime time) => new { dateTime = Clock(time), timeZone = "UTC" };
}
