using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using NutritionDiary.Wpf;

string directory = Path.Combine(Path.GetTempPath(), "caloriecontext-update-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var current = new Version(0, 6, 22);
    var latest = new Version(0, 6, 23);
    byte[] data = [13, 42, 29];

    using (var http = new HttpClient(new Stub(_ => new(HttpStatusCode.NotFound))))
    {
        var empty = await new ApplicationUpdates(http, directory).CheckAsync(current, default);
        Check(empty.Latest is null && empty.Available is null, "A repository with no public releases is handled.");
    }
    using (var http = new HttpClient(new Stub(request => Metadata(request, current, data))))
    {
        var same = await new ApplicationUpdates(http, directory).CheckAsync(current, default);
        Check(same.Latest == current && same.Available is null, "The installed version is not offered as an update.");
    }
    using (var http = new HttpClient(new Stub(request => Metadata(request, latest, data, digest: "invalid"))))
    {
        var unsigned = await new ApplicationUpdates(http, directory).CheckAsync(current, default);
        Check(unsigned.Latest == latest && unsigned.Available is null, "A release needs a published SHA-256 digest.");
    }
    using (var http = new HttpClient(new Stub(request => request.RequestUri!.Host == "api.github.com"
        ? Metadata(request, latest, data) : new(HttpStatusCode.OK) { Content = new ByteArrayContent([13, 42, 30]) })))
    {
        var app = new ApplicationUpdates(http, directory);
        var candidate = (await app.CheckAsync(current, default)).Available!;
        await RejectAsync(() => app.InstallAsync(candidate, new Progress<int>(_ => { }), default));
        Check(!Directory.EnumerateFileSystemEntries(directory).Any(), "A checksum failure leaves no installed or partial version.");
    }
    using (var http = new HttpClient(new Stub(request => request.RequestUri!.Host == "api.github.com"
        ? Metadata(request, latest, data) : Redirect("https://not-a-release.example/package.zip"))))
    {
        var app = new ApplicationUpdates(http, directory);
        var candidate = (await app.CheckAsync(current, default)).Available!;
        await RejectAsync(() => app.InstallAsync(candidate, new Progress<int>(_ => { }), default));
        Check(!Directory.EnumerateFileSystemEntries(directory).Any(), "The download rejects untrusted redirects and clears staging.");
    }

    if (args is [string package, string publishedExe])
    {
        var actual = Version.Parse(FileVersionInfo.GetVersionInfo(publishedExe).FileVersion!);
        var version = new Version(actual.Major, actual.Minor, actual.Build);
        var older = new Version(version.Major, version.Minor, Math.Max(0, version.Build - 1));
        byte[] packageBytes = File.ReadAllBytes(package);
        using var http = new HttpClient(new Stub(request => request.RequestUri!.Host switch
        {
            "api.github.com" => Metadata(request, version, packageBytes),
            "github.com" => Redirect("https://release-assets.githubusercontent.com/fixture.zip"),
            "release-assets.githubusercontent.com" => new(HttpStatusCode.OK) { Content = new ByteArrayContent(packageBytes) },
            _ => throw new InvalidOperationException("Unexpected endpoint.")
        }));
        var app = new ApplicationUpdates(http, directory);
        var available = (await app.CheckAsync(older, default)).Available!;
        string executable = await app.InstallAsync(available, new Progress<int>(_ => { }), default);
        Check(File.Exists(executable) && app.FindReadyUpgrade(older) is null,
            "A verified version is staged, with the previous launcher available until startup succeeds.");
        app.MarkStarted(Path.GetDirectoryName(executable)!, version);
        Check(app.FindReadyUpgrade(older) == executable && app.FindReadyUpgrade(version) is null,
            "An older shortcut discovers the started release and the new version does not redirect itself.");
        Check(await app.InstallAsync(available, new Progress<int>(_ => { }), default) == executable,
            "Retrying installation reuses the completed version.");
        Console.WriteLine("PASS: verified release package installed side by side and activated after the startup marker.");
    }

    Console.WriteLine("PASS: application release discovery, version filtering, SHA-256 checks, redirect validation, and staging cleanup.");
}
finally
{
    Directory.Delete(directory, recursive: true);
}

static HttpResponseMessage Metadata(HttpRequestMessage request, Version version, byte[] bytes, string? digest = null)
{
    Check(request.RequestUri!.AbsoluteUri == "https://api.github.com/repos/Lolliesoft/Nutrition/releases/latest",
        "Release checks use the CalorieContext repository.");
    return new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            tag_name = $"v{version}", draft = false, prerelease = false,
            assets = new[]
            {
                new { name = $"CalorieContext_v{version}_Windows-x64.zip", state = "uploaded", size = bytes.Length,
                    digest = digest ?? "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)) }
            }
        })
    };
}

static HttpResponseMessage Redirect(string destination)
{
    var response = new HttpResponseMessage(HttpStatusCode.Redirect);
    response.Headers.Location = new(destination);
    return response;
}

static async Task RejectAsync(Func<Task<string>> attempt)
{
    try { await attempt(); }
    catch (InvalidDataException) { return; }
    throw new InvalidOperationException("Expected the updater to reject the package.");
}

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
}

sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(reply(request));
}
