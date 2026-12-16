using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CalorieContext.Mobile;

// Only fetch the user-selected document. No scripts, cookies, subresources or diary data.
internal sealed class RecipeLinkClient(HttpClient http)
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private static readonly Lazy<HttpClient> Shared = new(() => new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = ConnectPublicAsync,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    }));

    internal static RecipeLinkClient Default => new(Shared.Value);

    internal static bool IsAllowed(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            uri.UserInfo.Length > 0 || uri.HostNameType != UriHostNameType.Dns || uri.AbsoluteUri.Length > 4096)
            return false;
        try
        {
            string host = uri.IdnHost.TrimEnd('.');
            return host.Contains('.') && !host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        }
        catch (UriFormatException) { return false; }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var bytes = address.GetAddressBytes();
        if (bytes.Length == 16)
            return (bytes[0] & 0xe0) == 0x20 && !(bytes[0] == 0x20 &&
                (bytes[1] == 2 || bytes[1] == 1 && (bytes[2] == 0 || bytes[2] == 0x0d && bytes[3] == 0xb8)));
        return bytes[0] is not (0 or 10 or 127 or >= 224) &&
            !(bytes[0] == 169 && bytes[1] == 254 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
              bytes[0] == 192 && bytes[1] is 0 or 168 || bytes[0] == 100 && bytes[1] is >= 64 and <= 127 ||
              bytes[0] == 198 && bytes[1] is 18 or 19 || bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100 ||
              bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113);
    }

    // Connect to the address that was checked, retaining the host name for TLS verification.
    private static async ValueTask<Stream> ConnectPublicAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token).ConfigureAwait(false);
        foreach (var address in addresses.Where(IsPublic))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(address, endpoint.Port, token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException) { socket.Dispose(); }
            catch { socket.Dispose(); throw; }
        }
        throw new HttpRequestException("No public connection to the recipe website.");
    }

    internal async Task<ImportedRecipe> FetchAsync(string link, CancellationToken cancellation)
    {
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri) || !IsAllowed(uri))
            throw new InvalidDataException("Paste a public recipe link beginning with https://.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        for (int hop = 0; hop <= 4; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("CalorieContext/0.7 (Android; Recipe Import)");
            request.Headers.Accept.ParseAdd("text/html, application/xhtml+xml");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (response.Headers.Location is not { } location || !Uri.TryCreate(uri, location, out var next) || !IsAllowed(next))
                    throw new InvalidDataException("The website redirected to an unsupported link. Paste the ingredients below.");
                uri = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() is not (null or "text/html" or "application/xhtml+xml"))
                throw new InvalidDataException("Choose a recipe webpage or paste the ingredients below.");
            const string tooBig = "This page is too large. Paste the ingredients below.";
            if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException(tooBig);
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            byte[] chunk = ArrayPool<byte>.Shared.Rent(16384);
            try
            {
                while (await input.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false) is int count && count > 0)
                {
                    if (buffer.Length + count > MaxBytes) throw new InvalidDataException(tooBig);
                    buffer.Write(chunk, 0, count);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(chunk); }
            var charset = response.Content.Headers.ContentType?.CharSet?.Trim('"').ToLowerInvariant();
            var encoding = charset is "iso-8859-1" or "latin1" ? Encoding.Latin1 : Encoding.UTF8;
            return ImportedRecipe.FromHtml(encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length), uri);
        }
        throw new InvalidDataException("Too many redirects. Try the final recipe link or paste the ingredients.");
    }
}
