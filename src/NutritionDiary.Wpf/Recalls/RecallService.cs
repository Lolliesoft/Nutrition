using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Xml;

namespace NutritionDiary.Wpf;

internal sealed record RecallSnapshot(DateTimeOffset CheckedAt, int UnavailablePages, RecallNotice[] Notices);

internal sealed record RecallFeedState(RecallSource Source, RecallSnapshot? Snapshot, bool RefreshFailed = false,
    bool CacheWriteFailed = false)
{
    internal bool IsFresh(DateTimeOffset now) => !RefreshFailed && Snapshot is { CheckedAt: var checkedAt } &&
        now - checkedAt is { TotalHours: >= 0 and <= 24 };
}

internal sealed record RecallMatch(RecallSource Source, RecallNotice Notice, RecalledPackage Package,
    bool Fresh, bool ExactLot);

internal sealed class RecallService
{
    private const int MaxFeedNotices = 30;
    private const int MaxCacheBytes = 8 * 1024 * 1024;
    private static readonly HttpClient SharedHttp = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 2 * 1024 * 1024,
        DefaultRequestHeaders = { UserAgent = { new("CalorieContext", null) } }
    };

    private readonly string directory;
    private readonly HttpClient http;
    private readonly TimeProvider clock;
    private readonly object refreshLock = new();
    private volatile RecallFeedState[] feeds;
    private Task? refresh;

    public RecallService(string directory, HttpClient? http = null, TimeProvider? clock = null)
    {
        this.directory = directory;
        this.http = http ?? SharedHttp;
        this.clock = clock ?? TimeProvider.System;
        feeds = RecallSource.All.Select(source => new RecallFeedState(source, Load(source))).ToArray();
    }

    internal DateTimeOffset Now => clock.GetUtcNow();

    internal IEnumerable<RecallFeedState> FeedsFor(RecallMarket? market) =>
        feeds.Where(feed => market is null || feed.Source.Market == market);

    internal IReadOnlyList<RecallMatch> Find(string? barcode, RecallMarket? market, string? lot)
    {
        if (ProductIdentity.Gtin(barcode) is not string gtin) return [];
        string? lotCode = lot?.Trim();
        var now = Now;
        return FeedsFor(market).SelectMany(feed =>
        {
            bool fresh = feed.IsFresh(now);
            return (feed.Snapshot?.Notices ?? []).SelectMany(notice => notice.Packages
                .Where(package => package.Barcode == gtin)
                .Select(package => new RecallMatch(feed.Source, notice, package, fresh && notice.Current,
                    fresh && notice.Current && package.ProductListed && market == feed.Source.Market &&
                    !string.IsNullOrEmpty(lotCode) && package.LotCodes.Contains(lotCode, StringComparer.OrdinalIgnoreCase))));
        })
        .OrderByDescending(match => match.ExactLot)
        .ThenByDescending(match => match.Package.ProductListed)
        .ThenByDescending(match => match.Notice.Item.Published)
        .ToArray();
    }

    internal Task RefreshAsync()
    {
        lock (refreshLock)
        {
            if (refresh is { IsCompleted: false }) return refresh;
            refresh = RefreshFeedsAsync(feeds);
            return refresh;
        }
    }

    private async Task RefreshFeedsAsync(RecallFeedState[] previous)
    {
        feeds = await Task.WhenAll(previous.Select(RefreshFeedAsync)).ConfigureAwait(false);
    }

    private async Task<RecallFeedState> RefreshFeedAsync(RecallFeedState previous)
    {
        var source = previous.Source;
        RecallItem[] items;
        try
        {
            string xml = await http.GetStringAsync(source.Feed).ConfigureAwait(false);
            items = RecallNoticeReader.ReadFeed(source, xml);
        }
        catch (Exception error) when (IsReadFailure(error))
        {
            return previous with { RefreshFailed = true };
        }

        var older = (previous.Snapshot?.Notices ?? []).ToDictionary(notice => notice.Item.Url, StringComparer.Ordinal);
        var notices = new RecallNotice?[Math.Min(items.Length, MaxFeedNotices)];
        await Parallel.ForEachAsync(Enumerable.Range(0, notices.Length), new ParallelOptions { MaxDegreeOfParallelism = 3 },
            async (index, cancellationToken) =>
            {
                var item = items[index];
                try
                {
                    string html = await http.GetStringAsync(item.Url, cancellationToken).ConfigureAwait(false);
                    notices[index] = RecallNoticeReader.ReadNotice(source, item, html);
                }
                catch (Exception error) when (IsReadFailure(error))
                {
                    if (older.TryGetValue(item.Url, out var cached)) notices[index] = cached with { Item = item, Current = false };
                }
            }).ConfigureAwait(false);
        int unavailable = items.Length - notices.Length + notices.Count(notice => notice is not { Current: true });
        var snapshot = new RecallSnapshot(Now, unavailable, notices.OfType<RecallNotice>().ToArray());
        bool saved = Save(source, snapshot);
        return new(source, snapshot, CacheWriteFailed: !saved);
    }

    private static bool IsReadFailure(Exception error) =>
        error is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or XmlException or InvalidOperationException;

    private string CachePath(RecallSource source) => Path.Combine(directory, $"{source.Market}.json");

    private RecallSnapshot? Load(RecallSource source)
    {
        try
        {
            string file = CachePath(source);
            if (!File.Exists(file) || new FileInfo(file).Length > MaxCacheBytes) return null;
            using var data = File.OpenRead(file);
            var snapshot = JsonSerializer.Deserialize<RecallSnapshot>(data);
            if (snapshot?.Notices is null || snapshot.CheckedAt == default || snapshot.UnavailablePages < 0 ||
                snapshot.Notices.Any(notice => notice?.Item is null || notice.Item.Title is null || notice.Distribution is null ||
                    source.NoticeUri(notice.Item.Url)?.AbsoluteUri != notice.Item.Url || notice.Packages is null ||
                    notice.Packages.Any(package => package?.Barcode is null || package.LotCodes is null ||
                        package.Product is null || package.Details is null)) ||
                snapshot.Notices.Select(notice => notice.Item.Url).Distinct().Count() != snapshot.Notices.Length) return null;
            return snapshot;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private bool Save(RecallSource source, RecallSnapshot snapshot)
    {
        string file = CachePath(source);
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            using (var output = File.Create(temporary)) JsonSerializer.Serialize(output, snapshot);
            File.Move(temporary, file, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }
    }
}
