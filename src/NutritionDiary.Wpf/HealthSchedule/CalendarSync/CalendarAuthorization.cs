using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;

namespace NutritionDiary.Wpf;

internal sealed record CalendarCredential(string ClientId, string? ClientSecret, string RefreshToken);
internal sealed record CalendarAccess(string AccessToken, CalendarCredential Credential);

internal sealed class CalendarAuthorization(HttpClient http, CalendarProvider provider)
{
    // Desktop OAuth registrations already use this redirect path.
    internal const string CallbackPath = "/caloriesoft-calendar/";
    private bool Google => provider == CalendarProvider.Google;
    private string AuthorizeUrl => Google ? "https://accounts.google.com/o/oauth2/v2/auth"
        : "https://login.microsoftonline.com/common/oauth2/v2.0/authorize";
    private string TokenUrl => Google ? "https://oauth2.googleapis.com/token"
        : "https://login.microsoftonline.com/common/oauth2/v2.0/token";

    internal async Task<CalendarAccess> SignInAsync(string clientId, string? clientSecret, Action<Uri> openBrowser,
        Action authorizationReceived, CancellationToken cancel)
    {
        if (Google ? !clientId.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) : !Guid.TryParse(clientId, out _))
            throw new CalendarSyncException("Enter the client ID from the provider’s desktop app registration.");

        string state = RandomKey();
        string verifier = RandomKey();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.ExclusiveAddressUse = true;
        listener.Start();
        string host = Google ? "127.0.0.1" : "localhost";
        string redirect = $"http://{host}:{((IPEndPoint)listener.LocalEndpoint).Port}{CallbackPath}";
        var arguments = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirect,
            ["response_type"] = "code",
            ["scope"] = Google ? GoogleHealthCalendar.Scope : "offline_access " + OutlookHealthCalendar.Scope,
            ["state"] = state,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            ["prompt"] = Google ? "consent select_account" : "select_account"
        };
        if (Google) arguments["access_type"] = "offline";
        string query = string.Join('&', arguments.Select(item => $"{item.Key}={Uri.EscapeDataString(item.Value)}"));
        openBrowser(new Uri(AuthorizeUrl + "?" + query));

        string code = await AwaitCodeAsync(listener, state, cancel);
        authorizationReceived();
        return await RequestTokenAsync(new(clientId, Google ? clientSecret : null, ""), new()
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = redirect
        }, cancel);
    }

    internal Task<CalendarAccess> RefreshAsync(CalendarCredential credential, CancellationToken cancel) =>
        RequestTokenAsync(credential, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = credential.RefreshToken }, cancel);

    private async Task<CalendarAccess> RequestTokenAsync(CalendarCredential credential, Dictionary<string, string> form, CancellationToken cancel)
    {
        form["client_id"] = credential.ClientId;
        if (Google && !string.IsNullOrEmpty(credential.ClientSecret)) form["client_secret"] = credential.ClientSecret;
        using var content = new FormUrlEncodedContent(form);
        using var response = await http.PostAsync(TokenUrl, content, cancel);
        if (!response.IsSuccessStatusCode) throw new CalendarSyncException(await ExplainTokenFailureAsync(response, credential, cancel));
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
        var data = document.RootElement;
        if (ReadToken(data, "access_token") is not { Length: > 0 } access || !string.Equals(ReadToken(data, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase))
            throw new CalendarSyncException("The provider returned an invalid calendar authorization.");
        string refresh = ReadToken(data, "refresh_token") ?? credential.RefreshToken;
        if (refresh.Length == 0) throw new CalendarSyncException("Approve calendar access in your browser so CalorieContext can reconnect for sync.");
        return new(access, credential with { RefreshToken = refresh });
    }

    private async Task<string> ExplainTokenFailureAsync(HttpResponseMessage response, CalendarCredential credential, CancellationToken cancel)
    {
        string? code = null;
        string? description = null;
        try
        {
            using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancel), cancellationToken: cancel);
            code = ReadToken(result.RootElement, "error");
            description = ReadToken(result.RootElement, "error_description");
        }
        catch (JsonException) { }

        if (Google && string.IsNullOrEmpty(credential.ClientSecret) &&
            (code is "invalid_client" or "unauthorized_client" || code == "invalid_request" &&
                description?.Contains("client_secret", StringComparison.OrdinalIgnoreCase) == true))
            return "Google needs the desktop client secret for this registration. Enter it in CalorieContext and sign in again.";

        return code switch
        {
            "invalid_client" or "unauthorized_client" => "The provider rejected the desktop app credentials. Check the client ID and any required client secret, then sign in again.",
            "invalid_grant" when credential.RefreshToken.Length > 0 => "Calendar authorization expired or was revoked. Choose Sign in again to reconnect.",
            "invalid_grant" => "The provider declined this sign-in response. Start a new browser sign-in from Calendar sync.",
            "access_denied" => "The provider denied calendar access. Check the app registration and the approved account.",
            _ => $"The provider’s sign-in service returned HTTP {(int)response.StatusCode}. Check the desktop app registration and try again."
        };
    }

    private static string? ReadToken(JsonElement obj, string key) => obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string RandomKey() => Base64Url(RandomNumberGenerator.GetBytes(32));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task<string> AwaitCodeAsync(TcpListener listener, string state, CancellationToken cancel)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancel);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            var stream = client.GetStream();
            (string? Code, bool HasState) result;
            try { result = await ReadCallbackAsync(stream, state, deadline.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { continue; }
            catch (IOException) { continue; }
            try { await ReplyAsync(stream, result.HasState, result.Code is not null, deadline.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
            catch (IOException) { }
            if (!result.HasState) continue;
            return result.Code ?? throw new CalendarSyncException("Calendar access was declined in the browser.");
        }
    }

    private static async Task<(string? Code, bool HasState)> ReadCallbackAsync(NetworkStream stream, string state, CancellationToken cancel)
    {
        var buffer = new byte[16 * 1024];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), cancel);
            if (read == 0) return default;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0) continue;
            int lineEnd = buffer.AsSpan(0, length).IndexOf("\r\n"u8);
            var requestLine = Encoding.ASCII.GetString(buffer, 0, lineEnd).Split(' ');
            if (requestLine.Length != 3 || requestLine[0] != "GET" || !requestLine[1].StartsWith(CallbackPath + "?", StringComparison.Ordinal))
                return default;

            var query = HttpUtility.ParseQueryString(requestLine[1][(CallbackPath.Length + 1)..]);
            if (query.GetValues("state") is not [var received] ||
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(received), Encoding.ASCII.GetBytes(state))) return default;
            return (query.GetValues("code") is [var code] && code.Length > 0 && query["error"] is null ? code : null, true);
        }
        return default;
    }

    private static Task ReplyAsync(NetworkStream stream, bool valid, bool approved, CancellationToken cancel)
    {
        string message = approved ? "Sign-in response received. Return to CalorieContext and keep Calendar sync open until it shows Connected or gives you a next step."
            : valid ? "Calendar access was declined. You can return to CalorieContext." : "This callback does not match the active sign-in.";
        string response = $"HTTP/1.1 {(valid ? "200 OK" : "400 Bad Request")}\r\nContent-Type: text/plain; charset=utf-8\r\n" +
            $"Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\nContent-Length: {message.Length}\r\n\r\n{message}";
        return stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancel).AsTask();
    }
}
