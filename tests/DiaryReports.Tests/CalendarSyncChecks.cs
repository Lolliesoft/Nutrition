using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using NutritionDiary.Wpf;

internal static class CalendarSyncChecks
{
    private static readonly DateTime Start = new(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc);
    private static readonly CalendarFields Initial = new("Follow-up", "Clinic", false, Start, Start.AddHours(1));
    private static readonly TimeZoneInfo LocalZone = HealthSchedule.Zone("America/New_York", TimeZoneInfo.Utc)!;
    private const string LocalUid = "fixture@caloriesoft.local";

    internal static async Task RunAsync()
    {
        await ReconcileAsync();
        await RecoverCreationAsync();
        await ProviderRequestsAsync();
        await AuthorizationAsync();
        await ConnectionFailuresAsync();
        Console.WriteLine("Calendar sync, provider payloads, loopback sign-in, conflict, retry, and privacy checks passed.");
    }

    private static async Task ReconcileAsync()
    {
        var local = new ScheduleFixture();
        var remote = new CloudFixture();
        var sync = new HealthCalendarSync(local, remote, LocalZone);
        var first = Initial.ToHealthEvent(LocalUid, null, true, LocalZone) with { Notes = "Private notes", LabResultId = 42, ReminderMinutes = 15 };
        Require(first.Start.Hour == 12 && CalendarFields.FromHealthEvent(first, LocalZone) == Initial, "UTC must round-trip through local editing");
        var repeatedHour = Initial with { Start = new(2026, 11, 1, 6, 30, 0, DateTimeKind.Utc), End = new(2026, 11, 1, 7, 0, 0, DateTimeKind.Utc) };
        var fallBack = repeatedHour.ToHealthEvent(LocalUid, null, true, LocalZone);
        Require(fallBack.ZoneId == "UTC" && CalendarFields.FromHealthEvent(fallBack, LocalZone) == repeatedHour, "Both sides of the fall-back hour must stay distinct");

        local.Rows[first.Uid] = first;
        var other = first with { Uid = "local-only", Title = "Local only" };
        local.Rows[other.Uid] = other;
        local.PutLink(CalendarSyncLink.New(first.Uid, includeDetails: false));
        var online = Initial with { Title = "Created online", AllDay = true, Start = Start.Date, End = Start.Date.AddDays(2) };
        remote.Rows["online"] = new("online", online, "1");
        remote.Rows["series"] = new("series", null, "1");

        var result = await sync.RunAsync(UnexpectedConflict, default);
        var cloudId = local.Bindings[first.Uid].RemoteId!;
        Require(result == new CalendarSyncResult(1, 1, 0, 1, 0), "Initial sync should send only the queued appointment and import the supported online appointment");
        Require(remote.Rows[cloudId].Fields == Initial.WithPrivacy(false), "Private shares send a generic title and no location");
        Require(local.Rows[other.Uid] == other && local.Rows.Values.Single(row => row.Title == "Created online").End == online.End,
            "Unlinked local events and the exclusive all-day end must be preserved");
        Require(await sync.RunAsync(UnexpectedConflict, default) == new CalendarSyncResult(0, 0, 0, 1, 0), "Sync must be idempotent");

        var cloudEdit = Initial with { Title = "Edited online", Location = "Another location", Start = Start.AddMinutes(30) };
        remote.Rows[cloudId] = remote.Rows[cloudId] with { Fields = cloudEdit };
        await sync.RunAsync(UnexpectedConflict, default);
        var edited = local.Rows[first.Uid];
        Require(edited.Title == first.Title && edited.Location == first.Location && edited.Notes == first.Notes && edited.LabResultId == 42 &&
            edited.ReminderMinutes == 15 && CalendarFields.FromHealthEvent(edited, LocalZone)?.Start == cloudEdit.Start,
            "Remote time edits must preserve private CalorieContext fields");

        local.Rows[first.Uid] = edited with { End = edited.End.AddHours(1) };
        var both = cloudEdit with { End = Start.AddHours(3) };
        remote.Rows[cloudId] = remote.Rows[cloudId] with { Fields = both };
        var pause = await sync.RunAsync(_ => CalendarSyncChoice.Later, default);
        Require(pause.Deferred == 1 && remote.Rows[cloudId].Fields == both, "Leaving a conflict for later must preserve both copies");
        await sync.RunAsync(_ => CalendarSyncChoice.UseLocal, default);
        Require(remote.Rows[cloudId].Fields?.End == Start.AddHours(2) && remote.Rows[cloudId].Fields?.Title == both.Title,
            "Choosing the local time must leave provider-side text on a date-only link intact");

        remote.Rows.Remove(cloudId);
        var protectedRemoval = await sync.RunAsync(conflict => conflict.Local?.LabResultId == 42 && conflict.Remote is null
            ? CalendarSyncChoice.UseLocal : UnexpectedConflict(conflict), default);
        var restored = local.Bindings[first.Uid].RemoteId!;
        Require(protectedRemoval.Sent == 1 && restored != cloudId && remote.Rows.Values.Count(row => row.Id == restored) == 1,
            "Restoring a removed provider event must create one replacement and retain the local details");

        remote.HiddenFromList = restored;
        var moving = await sync.RunAsync(UnexpectedConflict, default);
        Require(moving.Deferred == 1 && local.Rows.ContainsKey(first.Uid) && remote.Rows.ContainsKey(restored),
            "A record missing from the calendar listing but retrievable by ID is deferred without either copy changing");
        remote.HiddenFromList = null;

        local.Rows.Remove(first.Uid);
        await sync.RunAsync(UnexpectedConflict, default);
        Require(!remote.Rows.ContainsKey(restored) && !local.Bindings.ContainsKey(first.Uid), "Local removal should reach the linked provider event");
        remote.Rows.Remove("online");
        await sync.RunAsync(UnexpectedConflict, default);
        Require(local.Rows.Count == 1 && local.Rows.ContainsKey(other.Uid), "Remote removal should reach an unchanged plain local copy");
    }

    private static async Task RecoverCreationAsync()
    {
        var local = new ScheduleFixture();
        var remote = new CloudFixture { LoseCreateReply = true };
        var sync = new HealthCalendarSync(local, remote, LocalZone);
        local.Rows[LocalUid] = Initial.ToHealthEvent(LocalUid, null, true, LocalZone);
        local.PutLink(CalendarSyncLink.New(LocalUid, true));
        try { await sync.RunAsync(UnexpectedConflict, default); throw new InvalidOperationException("The test must lose the create response"); }
        catch (HttpRequestException) { }
        Require(local.Bindings[LocalUid].RemoteId is null && local.Bindings[LocalUid].Baseline == Initial && remote.Rows.Count == 1,
            "The pending payload must survive an uncertain create");
        local.Rows[LocalUid] = local.Rows[LocalUid] with { Title = "Edited while offline" };
        await sync.RunAsync(UnexpectedConflict, default);
        Require(remote.Rows.Count == 1 && local.Rows.Count == 1 && remote.Rows.Values.Single().Fields?.Title == "Edited while offline",
            "Recover the original online ID and send later edits without duplicating it");
        var link = local.Bindings[LocalUid];
        local.Bindings.Clear();
        local.Ignored.Add(link.RemoteId!);
        await sync.RunAsync(UnexpectedConflict, default);
        Require(local.Rows.Count == 1 && remote.Rows.Count == 1, "Detached online events should not be imported again");
    }

    private static async Task ProviderRequestsAsync()
    {
        const string googleEvent = """{"id":"g1","etag":"\"old\"","eventType":"default","summary":"Follow-up","location":"Clinic","start":{"dateTime":"2026-12-07T12:00:00-05:00"},"end":{"dateTime":"2026-12-07T13:00:00-05:00"}}""";
        const string outlookEvent = """{"id":"o1","@odata.etag":"W/\"old\"","type":"singleInstance","isOrganizer":true,"isAllDay":true,"subject":"All day","start":{"dateTime":"2026-12-07T05:00:00.0000000","timeZone":"UTC"},"end":{"dateTime":"2026-12-09T05:00:00.0000000","timeZone":"UTC"},"originalStartTimeZone":"Eastern Standard Time","originalEndTimeZone":"Eastern Standard Time"}""";
        int requests = 0;
        using var googleHttp = new HttpClient(new FakeHttp(async request =>
        {
            requests++;
            Require(request.RequestUri?.Host == "www.googleapis.com" && request.Headers.Authorization?.Parameter == "google-test-token", "Google token must stay on its API origin");
            var uri = request.RequestUri!;
            if (request.Method == HttpMethod.Patch)
            {
                Require(request.Headers.IfMatch.Single().Tag == "\"old\"", "Google PATCH needs the observed ETag");
                var json = await ReadBodyAsync(request);
                Require(json.GetProperty("start").GetProperty("dateTime").GetString() == "2026-12-07T18:00:00Z" &&
                    !json.TryGetProperty("summary", out _) && !json.TryGetProperty("description", out _), "Private update should send timing fields only");
                return new(HttpStatusCode.PreconditionFailed);
            }
            if (uri.AbsolutePath.EndsWith("/g1", StringComparison.Ordinal)) return Json(googleEvent);
            Require(uri.AbsolutePath == "/calendar/v3/calendars/dedicated%40test/events", "Google requests must use the selected calendar ID");
            if (request.Method == HttpMethod.Post)
            {
                var json = await ReadBodyAsync(request);
                Require(json.GetProperty("id").GetString() == "12345678" && json.GetProperty("visibility").GetString() == "private" &&
                    json.GetProperty("extendedProperties").GetProperty("private").GetProperty("caloriesoftOperation").GetString() == "12345678",
                    "Google create needs a private event and stable caller-supplied identity");
                return Json(googleEvent);
            }
            return uri.Query.Contains("pageToken=second", StringComparison.Ordinal) ? Json("""{"kind":"calendar#events","accessRole":"owner","items":[]}""") :
                Json("""{"kind":"calendar#events","accessRole":"owner","nextPageToken":"second","items":[""" + googleEvent + "]}");
        }));
        var google = new GoogleHealthCalendar(googleHttp, "google-test-token", "dedicated@test");
        var item = (await google.ListEventsAsync(default)).Single();
        Require(item.Fields == Initial && requests == 2, "Google pagination and offset parsing must preserve the meeting instant");
        await google.CreateEventAsync("12345678", Initial, default);
        try
        {
            await google.UpdateEventAsync(item, Initial.WithPrivacy(false) with { Start = Start.AddHours(1), End = Start.AddHours(2) }, false, default);
            throw new InvalidOperationException("A Google 412 must make the update retryable");
        }
        catch (CalendarChangedException) { }

        using var outlookHttp = new HttpClient(new FakeHttp(async request =>
        {
            Require(request.RequestUri?.Host == "graph.microsoft.com" && request.Headers.Authorization?.Parameter == "outlook-test-token", "Outlook token must stay on its API origin");
            if (request.Method == HttpMethod.Post)
            {
                var data = await ReadBodyAsync(request);
                Require(data.GetProperty("transactionId").GetString() == "operation" && data.GetProperty("sensitivity").GetString() == "private" &&
                    data.GetProperty("isAllDay").GetBoolean() && data.GetProperty("end").GetProperty("dateTime").GetString() == "2026-12-09T00:00:00",
                    "Outlook create must preserve all-day boundaries and retry identity");
                return Json(outlookEvent);
            }
            return Json("{\"value\":[" + outlookEvent + "]}");
        }));
        var outlook = new OutlookHealthCalendar(outlookHttp, "outlook-test-token", "dedicated");
        var day = (await outlook.ListEventsAsync(default)).Single().Fields!;
        Require(day.AllDay && day.Start == Start.Date && day.End == Start.Date.AddDays(2), "A Graph all-day event written in local time must keep its date span");
        await outlook.CreateEventAsync("operation", day, default);

        using var maliciousPaging = new HttpClient(new FakeHttp(request =>
        {
            Require(request.RequestUri?.Host == "graph.microsoft.com", "Reject a next link before sending the bearer token");
            return Task.FromResult(Json("""{"value":[],"@odata.nextLink":"https://example.test/collect"}"""));
        }));
        try
        {
            await new OutlookHealthCalendar(maliciousPaging, "fixture-token", "dedicated").ListEventsAsync(default);
            throw new InvalidOperationException("Outlook must reject a cross-origin next link");
        }
        catch (CalendarSyncException) { }
    }

    private static async Task AuthorizationAsync()
    {
        foreach (var provider in Enum.GetValues<CalendarProvider>())
        {
            string? challenge = null;
            string? redirect = null;
            bool browserResponseReceived = false;
            using var http = new HttpClient(new FakeHttp(async request =>
            {
                string host = provider == CalendarProvider.Google ? "oauth2.googleapis.com" : "login.microsoftonline.com";
                Require(request.Method == HttpMethod.Post && request.RequestUri?.Host == host, "Tokens must use the provider’s HTTPS endpoint");
                var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync());
                bool refresh = form["grant_type"] == "refresh_token";
                if (!refresh)
                {
                    Require(browserResponseReceived, "The app should report the browser handoff before exchanging the code");
                    var actual = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!)))
                        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    Require(form["code"] == "fixture-code" && form["redirect_uri"] == redirect && actual == challenge, "Code exchange must carry the matching PKCE verifier");
                }
                else Require(form["refresh_token"] == "fixture-refresh", "Refresh must use the saved credential");
                return Json(refresh ? """{"access_token":"access","token_type":"Bearer"}"""
                    : """{"access_token":"access","token_type":"Bearer","refresh_token":"fixture-refresh"}""");
            }));
            using var browser = new HttpClient(new HttpClientHandler { UseProxy = false });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            Task? callback = null;
            var auth = new CalendarAuthorization(http, provider);
            string id = provider == CalendarProvider.Google ? "fixture.apps.googleusercontent.com" : "c98210f7-52bd-4a52-8381-4a98ff0536a3";
            var connected = await auth.SignInAsync(id, null, uri =>
            {
                var query = HttpUtility.ParseQueryString(uri.Query);
                challenge = query["code_challenge"];
                redirect = query["redirect_uri"];
                Require(query["code_challenge_method"] == "S256" && redirect!.EndsWith(CalendarAuthorization.CallbackPath, StringComparison.Ordinal),
                    "Sign-in must use PKCE and the registered callback path");
                callback = SendCallbackAsync(redirect!, query["state"]!);
            }, () => browserResponseReceived = true, timeout.Token);
            await callback!;
            Require(connected.AccessToken == "access" && (await auth.RefreshAsync(connected.Credential, timeout.Token)).Credential == connected.Credential,
                "A refresh response may keep the previous refresh token");

            async Task SendCallbackAsync(string callbackUrl, string state)
            {
                using var forged = await browser.GetAsync(callbackUrl + "?state=wrong&code=forged", timeout.Token);
                Require(forged.StatusCode == HttpStatusCode.BadRequest, "The callback must reject the wrong state");
                using var accepted = await browser.GetAsync(callbackUrl + "?state=" + state + "&code=fixture-code", timeout.Token);
                Require(accepted.IsSuccessStatusCode && (await accepted.Content.ReadAsStringAsync()).Contains("keep Calendar sync open", StringComparison.Ordinal),
                    "The browser should accept the matching state and direct the user to the app for the final result");
            }
        }
    }

    private static async Task ConnectionFailuresAsync()
    {
        using var apiDisabled = new HttpClient(new FakeHttp(_ => Task.FromResult(Json("""
            {"error":{"code":403,"message":"fixture project number", "details":[{"reason":"SERVICE_DISABLED"}]}}
            """, HttpStatusCode.Forbidden))));
        await ExpectSyncErrorAsync(() => new GoogleHealthCalendar(apiDisabled, "fixture-token", "").CreateCalendarAsync("CalorieContext Health", default),
            "The Google Calendar API is disabled in the Cloud project for this client. Enable the API in that project, then retry from Calendar sync.");

        using var scopeDenied = new HttpClient(new FakeHttp(_ => Task.FromResult(Json("""
            {"error":{"code":403,"errors":[{"reason":"insufficientPermissions"}]}}
            """, HttpStatusCode.Forbidden))));
        await ExpectSyncErrorAsync(() => new GoogleHealthCalendar(scopeDenied, "fixture-token", "").CreateCalendarAsync("CalorieContext Health", default),
            "Google Calendar permission is missing. Choose Sign in again and approve access to calendars created by CalorieContext.");

        using var badClient = new HttpClient(new FakeHttp(_ => Task.FromResult(Json("""
            {"error":"invalid_request","error_description":"client_secret is missing: fixture detail"}
            """, HttpStatusCode.BadRequest))));
        await ExpectSyncErrorAsync(() => new CalendarAuthorization(badClient, CalendarProvider.Google)
            .RefreshAsync(new("fixture.apps.googleusercontent.com", null, "fixture-refresh"), default),
            "Google needs the desktop client secret for this registration. Enter it in CalorieContext and sign in again.");
    }

    private static async Task ExpectSyncErrorAsync(Func<Task> action, string message)
    {
        try { await action(); }
        catch (CalendarSyncException error)
        {
            Require(error.Message == message, "Provider failures should have specific guidance without copying the provider's raw message");
            return;
        }
        throw new InvalidOperationException("The simulated provider failure should reach Calendar sync");
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpRequestMessage request)
    {
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
        return body.RootElement.Clone();
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status)
        { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static CalendarSyncChoice UnexpectedConflict(CalendarSyncConflict _) => throw new InvalidOperationException("Unexpected calendar conflict");
    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    private sealed class FakeHttp(Func<HttpRequestMessage, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => response(request);
    }

    private sealed class ScheduleFixture : ICalendarSyncSchedule
    {
        internal Dictionary<string, HealthEvent> Rows { get; } = [];
        internal Dictionary<string, CalendarSyncLink> Bindings { get; } = [];
        internal HashSet<string> Ignored { get; } = [];
        public IReadOnlyList<HealthEvent> Events() => Rows.Values.ToArray();
        public IReadOnlyList<CalendarSyncLink> Links() => Bindings.Values.ToArray();
        public bool IsIgnored(CloudCalendarEvent item) => Ignored.Contains(item.Id);
        public void PutLink(CalendarSyncLink link) => Bindings[link.LocalUid] = link;
        public void RemoveLink(string localUid) => Bindings.Remove(localUid);
        public void ApplyRemote(CalendarSyncLink link, HealthEvent? original, HealthEvent? updated)
        {
            if (updated is null) { Rows.Remove(link.LocalUid); RemoveLink(link.LocalUid); }
            else { Rows[link.LocalUid] = updated; PutLink(link); }
        }
    }

    private sealed class CloudFixture : IHealthCalendarApi
    {
        internal Dictionary<string, CloudCalendarEvent> Rows { get; } = [];
        internal bool LoseCreateReply { get; init; }
        internal string? HiddenFromList { get; set; }
        public Task<IReadOnlyList<CloudCalendarEvent>> ListEventsAsync(CancellationToken cancel) =>
            Task.FromResult<IReadOnlyList<CloudCalendarEvent>>(Rows.Values.Where(item => item.Id != HiddenFromList).ToArray());
        public Task<CloudCalendarEvent?> GetEventAsync(string id, CancellationToken cancel) => Task.FromResult(Rows.GetValueOrDefault(id));
        public Task<CloudCalendarEvent> CreateEventAsync(string operationId, CalendarFields fields, CancellationToken cancel)
        {
            var row = new CloudCalendarEvent(operationId, fields, "1", operationId);
            Rows.Add(row.Id, row);
            if (LoseCreateReply) throw new HttpRequestException("Simulated connection loss after creating an event");
            return Task.FromResult(row);
        }
        public Task UpdateEventAsync(CloudCalendarEvent current, CalendarFields desired, bool includeDetails, CancellationToken cancel)
        {
            Rows[current.Id] = current with { Fields = includeDetails ? desired : desired with { Title = current.Fields!.Title, Location = current.Fields.Location } };
            return Task.CompletedTask;
        }
        public Task DeleteEventAsync(CloudCalendarEvent current, CancellationToken cancel)
        {
            Rows.Remove(current.Id);
            return Task.CompletedTask;
        }
    }
}
