using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NutritionDiary.Wpf;

internal abstract class HealthCalendarApi(HttpClient http, string token, string calendarId, Uri origin) : IHealthCalendarApi
{
    protected string CalendarId { get; } = calendarId;
    protected abstract string CalendarPath { get; }
    protected abstract string CreatePath { get; }
    protected abstract string SelectedFields { get; }
    protected virtual string? Prefer => null;
    protected abstract object NewCalendarBody(string name);
    protected abstract CloudCalendarEvent ReadEvent(JsonElement data);
    protected abstract object NewEventBody(CalendarFields fields, string operationId);
    protected abstract object ChangedEventBody(CalendarFields fields, CalendarFields previous, bool includeDetails);
    protected virtual Task<string?> ExplainForbiddenAsync(HttpResponseMessage response, CancellationToken cancel) => Task.FromResult<string?>(null);
    protected string EventsPath => CalendarPath + "/events";
    private string EventPath(string id) => EventsPath + "/" + Uri.EscapeDataString(id);

    internal static HttpClient CreateHttpClient() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(45)
    };

    internal static HealthCalendarApi For(CalendarProvider provider, HttpClient client, string token, string id) => provider switch
    {
        CalendarProvider.Google => new GoogleHealthCalendar(client, token, id),
        CalendarProvider.Outlook => new OutlookHealthCalendar(client, token, id),
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    internal async Task<string> CreateCalendarAsync(string name, CancellationToken cancel) =>
        Required(await SendAsync(HttpMethod.Post, CreatePath, cancel, NewCalendarBody(name)), "id");

    internal async Task VerifyCalendarAsync(CancellationToken cancel)
    {
        var data = await SendAsync(HttpMethod.Get, CalendarPath, cancel);
        if (Required(data, "id") != CalendarId || IsTrue(data, "isDefaultCalendar") || IsFalse(data, "canEdit"))
            throw new CalendarSyncException("The dedicated CalorieContext calendar is unavailable for editing.");
    }

    public abstract Task<IReadOnlyList<CloudCalendarEvent>> ListEventsAsync(CancellationToken cancel);

    public async Task<CloudCalendarEvent?> GetEventAsync(string id, CancellationToken cancel)
    {
        var data = await SendAsync(HttpMethod.Get, EventPath(id) + "?" + SelectedFields, cancel, allowMissing: true);
        if (data.ValueKind == JsonValueKind.Undefined) return null;
        var item = ReadEvent(data);
        if (item.Id != id) throw InvalidResponse();
        return item.Removed ? null : item;
    }

    public virtual async Task<CloudCalendarEvent> CreateEventAsync(string operationId, CalendarFields fields, CancellationToken cancel)
    {
        var data = await SendAsync(HttpMethod.Post, EventsPath, cancel, NewEventBody(fields, operationId), allowConflict: true);
        if (data.ValueKind != JsonValueKind.Undefined) return ReadEvent(data);
        var existing = (await ListEventsAsync(cancel)).Where(item => !item.Removed && item.OperationId == operationId).ToArray();
        if (existing.Length == 1) return existing[0];
        throw new CalendarSyncException("The calendar could not confirm the pending event. Sync again to retry.");
    }

    public async Task UpdateEventAsync(CloudCalendarEvent current, CalendarFields desired, bool includeDetails, CancellationToken cancel)
    {
        var verified = await VerifyVersionAsync(current, cancel);
        await SendAsync(HttpMethod.Patch, EventPath(current.Id), cancel,
            ChangedEventBody(desired, verified.Fields!, includeDetails), verified.Version);
    }

    public async Task DeleteEventAsync(CloudCalendarEvent current, CancellationToken cancel)
    {
        var verified = await VerifyVersionAsync(current, cancel);
        await SendAsync(HttpMethod.Delete, EventPath(current.Id), cancel, version: verified.Version);
    }

    private async Task<CloudCalendarEvent> VerifyVersionAsync(CloudCalendarEvent current, CancellationToken cancel)
    {
        var latest = await GetEventAsync(current.Id, cancel);
        if (latest?.Fields is null || latest.Fields != current.Fields || latest.Version is null || latest.Version != current.Version)
            throw new CalendarChangedException();
        return latest;
    }

    protected async Task<JsonElement> SendAsync(HttpMethod method, string path, CancellationToken cancel,
        object? body = null, string? version = null, bool allowMissing = false, bool allowConflict = false)
    {
        if (!Uri.TryCreate(origin, path, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != origin.Host ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw InvalidResponse();
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (Prefer is string prefer) request.Headers.TryAddWithoutValidation("Prefer", prefer);
        if (version is not null && !request.Headers.IfMatch.TryParseAdd(version)) throw InvalidResponse();
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, cancel);
        var code = response.StatusCode;
        bool missing = code is HttpStatusCode.NotFound or HttpStatusCode.Gone;
        if (allowMissing && missing || allowConflict && code == HttpStatusCode.Conflict) return default;
        if (version is not null && (missing || code is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict))
            throw new CalendarChangedException();
        if (code is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity &&
            (method == HttpMethod.Patch || method == HttpMethod.Post && path == EventsPath))
            throw new CalendarEventRejectedException();
        if (code == HttpStatusCode.Forbidden && await ExplainForbiddenAsync(response, cancel) is { } detail)
            throw new CalendarSyncException(detail);
        if (!response.IsSuccessStatusCode) throw new CalendarSyncException(code switch
        {
            HttpStatusCode.Unauthorized => "Calendar authorization expired. Sign in again to reconnect.",
            HttpStatusCode.Forbidden => "The calendar provider denied access. Check the account and app permissions.",
            HttpStatusCode.NotFound or HttpStatusCode.Gone => "The dedicated calendar is unavailable. Check the account and calendar online.",
            HttpStatusCode.TooManyRequests => "The calendar provider is limiting requests. Try syncing again later.",
            _ => $"The calendar provider returned an error (HTTP {(int)code}). Try syncing again."
        });
        if (code == HttpStatusCode.NoContent || method == HttpMethod.Delete) return default;
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
        return json.RootElement.Clone();
    }

    protected static CalendarSyncException InvalidResponse() => new("The calendar provider returned an incomplete or unexpected response.");
    protected static JsonElement Property(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var property) ? property : default;
    protected static string? Value(JsonElement obj, string key) => Property(obj, key) is { ValueKind: JsonValueKind.String } value
        ? value.GetString() : null;
    protected static string Required(JsonElement obj, string key) => Value(obj, key) is { Length: > 0 } value ? value : throw InvalidResponse();
    protected static bool IsTrue(JsonElement obj, string key) => Property(obj, key).ValueKind == JsonValueKind.True;
    protected static bool IsFalse(JsonElement obj, string key) => Property(obj, key).ValueKind == JsonValueKind.False;
    protected static bool HasArrayItems(JsonElement obj, string key, int minimum = 1) =>
        Property(obj, key) is { ValueKind: JsonValueKind.Array } array && array.GetArrayLength() >= minimum;
    protected static bool HasValue(JsonElement obj, string key) => Property(obj, key).ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);
    protected static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    protected static string Clock(DateTime time) => HealthSchedule.Key(time);
    protected static DateTime Seconds(DateTime clock) => new(clock.Ticks - clock.Ticks % TimeSpan.TicksPerSecond, clock.Kind);

    protected static CalendarFields? BuildFields(string? title, string? location, bool allDay, DateTime start, DateTime end) =>
        end < start || allDay && end == start ? null : new(
            title?.Trim() is { Length: > 0 } text ? text : "Untitled event", location?.Trim() ?? "", allDay, Seconds(start), Seconds(end));
}
