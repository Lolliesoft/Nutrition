using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace NutritionDiary.Wpf;

internal sealed record ApplicationRelease(Version Version, long Bytes, string Digest);

internal sealed record ApplicationUpdateCheck(Version? Latest, ApplicationRelease? Available);

internal sealed class ApplicationUpdates(HttpClient http, string versionsDirectory)
{
    private const string ProgramName = "CalorieContext";
    private const string Executable = ProgramName + ".exe";
    private const string Repository = "Lolliesoft/Nutrition";
    private const string ReadyMarker = ".started";
    private const long MaxArchiveBytes = 512L * 1024 * 1024;
    private const long MaxInstalledBytes = 2L * 1024 * 1024 * 1024;
    private static readonly Uri LatestRelease = new($"https://api.github.com/repos/{Repository}/releases/latest");

    internal static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CalorieContext (Windows application updater)");
        return client;
    }

    internal async Task<ApplicationUpdateCheck> CheckAsync(Version current, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestRelease);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return new(null, null);
        response.EnsureSuccessStatusCode();
        var release = await response.Content.ReadFromJsonAsync<GitHubRelease>(cancellationToken: cancel).ConfigureAwait(false);
        if (release is null || release.Draft || release.Prerelease || !TryReadTag(release.Tag, out var version))
            return new(null, null);
        if (version <= current) return new(version, null);

        string packageName = PackageName(version);
        var matchingAsset = release.Assets?.FirstOrDefault(asset => asset.Name == packageName && asset.State == "uploaded");
        if (matchingAsset is null || matchingAsset.Size is <= 0 or > MaxArchiveBytes ||
            matchingAsset.Digest is not { Length: 71 } digest || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
            !digest.Skip(7).All(Uri.IsHexDigit))
            return new(version, null);

        return new(version, new(version, matchingAsset.Size, digest[7..]));
    }

    internal async Task<string> InstallAsync(ApplicationRelease release, IProgress<int> progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(versionsDirectory);
        if (!IsRealDirectory(versionsDirectory)) throw new IOException("The application update folder is unavailable.");

        string destination = VersionDirectory(release.Version);
        if (ValidateInstalledVersion(destination, release.Version) is { } existing) return existing;

        string stage = Path.Combine(versionsDirectory, ".download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            string archivePath = Path.Combine(stage, "application.zip");
            await DownloadAsync(release, archivePath, progress, cancel).ConfigureAwait(false);
            string payload = Path.Combine(stage, "application");
            await Task.Run(() => ExtractPackage(archivePath, payload), cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (ValidateInstalledVersion(payload, release.Version) is null)
                throw new InvalidDataException("The package does not contain the expected CalorieContext version.");

            try { Directory.Move(payload, destination); }
            catch (IOException) when (ValidateInstalledVersion(destination, release.Version) is not null)
            {
                // Another instance installed the same verified release.
            }
            return Path.Combine(destination, Executable);
        }
        finally
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    internal string? FindReadyUpgrade(Version current)
    {
        if (!IsRealDirectory(versionsDirectory)) return null;
        string? executable = null;
        foreach (string directory in Directory.EnumerateDirectories(versionsDirectory, "v*"))
        {
            if (!TryReadTag(Path.GetFileName(directory), out var version) || version <= current ||
                !File.Exists(Path.Combine(directory, ReadyMarker)) ||
                ValidateInstalledVersion(directory, version) is not { } candidate)
                continue;

            current = version;
            executable = candidate;
        }
        return executable;
    }

    internal void MarkStarted(string runningDirectory, Version version)
    {
        string destination = VersionDirectory(version);
        if (!Path.TrimEndingDirectorySeparator(Path.GetFullPath(runningDirectory)).Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)), StringComparison.OrdinalIgnoreCase) ||
            !IsRealDirectory(destination)) return;

        string marker = Path.Combine(destination, ReadyMarker);
        if (File.Exists(marker)) return;
        using var started = new FileStream(marker, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
    }

    internal static bool Start(string executable)
    {
        using var process = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        });
        return process is not null;
    }

    private async Task DownloadAsync(ApplicationRelease release, string path, IProgress<int> progress, CancellationToken cancel)
    {
        var download = new Uri($"https://github.com/{Repository}/releases/download/v{release.Version}/{PackageName(release.Version)}");
        using var response = await OpenDownloadAsync(download, cancel).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != release.Bytes)
            throw new InvalidDataException("The download size differs from the release package.");

        await using var input = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 65536, useAsync: true);
        using var checksum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536];
        long received = 0;
        int reported = -1;
        while (true)
        {
            int count = await input.ReadAsync(buffer, cancel).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > release.Bytes) throw new InvalidDataException("The update download exceeded its published size.");

            checksum.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), cancel).ConfigureAwait(false);
            int percent = (int)(received * 100 / release.Bytes);
            if (percent == reported) continue;
            progress.Report(percent);
            reported = percent;
        }

        if (received != release.Bytes || !CryptographicOperations.FixedTimeEquals(checksum.GetHashAndReset(), Convert.FromHexString(release.Digest)))
            throw new InvalidDataException("The update package did not pass its SHA-256 check.");
    }

    private async Task<HttpResponseMessage> OpenDownloadAsync(Uri url, CancellationToken cancel)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;

            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) response.EnsureSuccessStatusCode();
                if (response.Headers.Location is not Uri target || !Uri.TryCreate(url, target, out var next) ||
                    next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
                    next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                    throw new InvalidDataException("The update download redirected away from GitHub release storage.");
                url = next;
            }
        }
        throw new HttpRequestException("GitHub redirected the update too many times.");
    }

    private static void ExtractPackage(string archivePath, string destination)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > 10000 || archive.Entries.Any(entry => entry.Length > MaxInstalledBytes) ||
            archive.Entries.Sum(entry => entry.Length) > MaxInstalledBytes)
            throw new InvalidDataException("The update package is larger than expected.");
        archive.ExtractToDirectory(destination);
        if (Path.Exists(Path.Combine(destination, ReadyMarker)))
            throw new InvalidDataException("The update package contains an unexpected startup marker.");
    }

    private static string? ValidateInstalledVersion(string directory, Version expected)
    {
        if (!IsRealDirectory(directory)) return null;
        string exe = Path.Combine(directory, Executable);
        if (!File.Exists(exe) || !File.Exists(Path.Combine(directory, ProgramName + ".dll")) ||
            !File.Exists(Path.Combine(directory, ProgramName + ".deps.json")) ||
            !File.Exists(Path.Combine(directory, ProgramName + ".runtimeconfig.json")) ||
            !File.Exists(Path.Combine(directory, "Data", "catalog.sqlite")) ||
            (File.GetAttributes(exe) & FileAttributes.ReparsePoint) != 0) return null;

        var version = FileVersionInfo.GetVersionInfo(exe);
        return version.ProductName == ProgramName && version.FileMajorPart == expected.Major
            && version.FileMinorPart == expected.Minor && version.FileBuildPart == expected.Build ? exe : null;
    }

    private static bool IsRealDirectory(string path) => Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    private string VersionDirectory(Version version) => Path.Combine(versionsDirectory, $"v{version}");

    private static string PackageName(Version version) => $"{ProgramName}_v{version}_Windows-x64.zip";

    private static bool TryReadTag(string? tag, out Version version)
    {
        if (tag is { Length: > 1 } && tag[0] == 'v' && Version.TryParse(tag[1..], out var parsed) &&
            parsed.Build >= 0 && parsed.Revision < 0 && tag == $"v{parsed}")
        {
            version = parsed;
            return true;
        }
        version = new(0, 0, 0);
        return false;
    }

    private sealed record GitHubRelease(
        [property: JsonPropertyName("tag_name")] string? Tag,
        bool Draft, bool Prerelease, GitHubAsset[]? Assets);

    private sealed record GitHubAsset(string? Name, string? State, long Size, string? Digest);
}
