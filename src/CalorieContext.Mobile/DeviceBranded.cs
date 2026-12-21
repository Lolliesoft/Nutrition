using System.Security.Cryptography;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal static class DeviceBranded
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static BrandedCatalog? catalog;
    internal static bool CanReuse(string query) => Volatile.Read(ref catalog)?.CanReuse(query) == true;

    // The release APK exposes the asset as an uncompressed file range. The
    // cache fallback also supports fast deployment and compressed split APKs.
    internal static async Task<BrandedCatalog> OpenAsync(CancellationToken token = default)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (catalog != null && (cachePath == null || File.Exists(cachePath))) return catalog;
#if ANDROID
            try
            {
                var app = Android.App.Application.Context;
                using var fd = app.Assets!.OpenFd(BrandedCatalog.FileName);
                if (app.ApplicationInfo?.SourceDir is { } path && fd != null)
                    return catalog = new BrandedCatalog(path, fd.StartOffset, fd.Length);
            }
            catch (Exception ex) when (ex is Java.IO.IOException or IOException or InvalidDataException) { }
#endif
            var target = Path.Combine(FileSystem.CacheDirectory, $"usda-{BrandedCatalog.Digest[..12]}.ccb");
            var temp = target + ".tmp";
            if (!File.Exists(target) || !Valid(target))
            {
                try
                {
                    await using var asset = await FileSystem.Current.OpenAppPackageFileAsync(BrandedCatalog.FileName).ConfigureAwait(false);
                    await using (var output = File.Create(temp))
                        await asset.CopyToAsync(output, token).ConfigureAwait(false);
                    if (!Valid(temp)) throw new InvalidDataException("Incomplete USDA catalog.");
                    File.Move(temp, target, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            cachePath = target;
            return catalog = new BrandedCatalog(target);
        }
        finally { Gate.Release(); }
    }

    private static string? cachePath;
    private static bool Valid(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file)) == BrandedCatalog.Digest;
    }
}

public partial class FoodSearchPage
{
    private bool UsesOffline => scope == FoodScope.All && FoodSourcePicker.SelectedIndex == Sources.Length + 2;
    private CancellationTokenSource? packRequest;

    private void BrandedClicked(object? sender, EventArgs e) => FoodSourcePicker.SelectedIndex = Sources.Length + 2;

    private (string Query, BrandedHit[] Hits)? lastSearch;

    private async Task SearchPackAsync(string query, int request, FoodSearchResult[]? other = null, bool settled = false)
    {
        var search = new LabelSearch(query);
        if (search.InvalidCode || query.Length < 2)
        {
            ShowResults(other ?? [], search.InvalidCode ? "Check the barcode digits or enter an FDC ID."
                : "Search 2,010,212 USDA label records offline · October 2026. Enter a name, barcode or FDC ID.");
            return;
        }
        using var cancel = packRequest = new CancellationTokenSource();
        var token = cancel.Token;
        try
        {
            BrandedHit[] matches;
            if (!search.IsCode && lastSearch is { } cache && cache.Query == query)
                matches = cache.Hits;
            else
            {
                ShowResults(other ?? [], "Searching offline labels…");
                if (!search.IsCode && !DeviceBranded.CanReuse(query)) await Task.Delay(settled ? 200 : 360, token);
                var displayed = search.IsCode ? other?.Select(row => row.Product).OfType<SavedProduct>()
                    .Select(product => product.Favorite).ToHashSet() : null;
                matches = await Task.Run(async () => search.Find(await DeviceBranded.OpenAsync(token), token, displayed), token);
                if (request != searchVersion || token.IsCancellationRequested) return;
                if (!search.IsCode) lastSearch = (query, matches);
            }
            if (other != null)
            {
                // Show ordinary results immediately, keeping the first few stable
                // when the larger label search completes.
                var list = other.ToList();
                int take = search.IsCode ? matches.Length : 4;
                list.InsertRange(search.IsCode ? list.Count : Math.Min(3, list.Count),
                    matches.Take(take).Select(hit => new FoodSearchResult(hit)));
                ShowResults(list.ToArray(), list.Count == 0 ? "No foods match your search."
                    : matches.Length > take ? "Choose Branded for more offline matches." : null);
                return;
            }
            ShowResults(matches.Select(hit => new FoodSearchResult(hit)).ToArray(), matches.Length switch
            {
                0 => "No offline labels found. Try fewer words or choose USDA online.",
                BrandedCatalog.MaxResults => "Top 40 groups · narrow by brand or barcode.",
                _ => "October 2026 · Check the label against your package."
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (request == searchVersion) ShowResults(other ?? [], "Offline USDA labels could not load. Please try again.");
        }
        finally { if (packRequest == cancel) packRequest = null; }
    }

    private bool loadingLabel;
    private async Task OpenPackedProductAsync(BrandedHit hit)
    {
        if (opening || loadingLabel) return;
        loadingLabel = true;
        int version = searchVersion;
        SearchBox.Unfocus();
        try
        {
            var (catalog, variants) = await Task.Run(async () =>
            {
                var catalog = await DeviceBranded.OpenAsync();
                return (catalog, catalog.Versions(hit));
            });
            if (version != searchVersion || variants.Length == 0) return;
            if (variants.Length > 1)
            {
                await OpenPageAsync(() => new LabelBrowserPage(catalog, variants, savedProducts, async product =>
                {
                    if (comparing)
                    {
                        await Navigation.PopAsync();
                        ToggleComparisonFood(new FoodSearchResult(product));
                    }
                    else
                    {
                        if (builder != null) await Navigation.PopAsync();
                        await OpenResultAsync(new FoodSearchResult(product));
                    }
                }, comparing ? "Select" : "Open"));
                return;
            }
            var product = await Task.Run(() => catalog.Load(variants[0]));
            if (version != searchVersion) return;
            var result = new FoodSearchResult(product);
            if (comparing) ToggleComparisonFood(result);
            else await OpenResultAsync(result);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (version == searchVersion) ShowUsdaStatus("This offline label could not load. Please try again.");
        }
        finally { loadingLabel = false; }
    }
}
