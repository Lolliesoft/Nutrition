using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record BarcodeMatch(SavedProduct Product, bool NeedsSave = false)
{
    public bool CanEdit => Product.Source == ProductSource.MyLabels;
    public bool CanReview => Product.Source == ProductSource.OpenFoodFacts;
    public bool CanLog => !NeedsSave;
    public string ReviewText => NeedsSave ? "Review match" : "View label";
    public string Serving => $"{Product.Serving} · {Product.Energy}";
}

public partial class BarcodePage : ContentPage
{
    private static readonly OpenFoodFactsClient Provider = OpenFoodFactsClient.Create(AppInfo.Current.VersionString);
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private string? resolvedBarcode;
    private IReadOnlyList<SavedProduct> saved = [];
    private SavedProduct? preview;
    private CancellationTokenSource? lookup;
    private bool opening;

    internal BarcodePage(DiaryStore diary, DateOnly day, string? meal, EntryDestination destination)
    {
        this.diary = diary;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        InitializeComponent();
        DiaryContext.Text = meal is null ? day.ToString("D") : $"{meal} · {day:D}";
        if (destination == EntryDestination.Draft)
            DiaryContext.Text = $"Draft for {DiaryContext.Text}";
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private bool IsCurrent(string barcode) =>
        IsTopPage && resolvedBarcode == barcode && GlobalTradeItemNumber.Normalize(BarcodeInput.Text) == barcode;

    protected override void OnDisappearing()
    {
        if (lookup is not null)
        {
            CancelLookup();
            ShowResults();
            ShowStatus(null);
        }
        base.OnDisappearing();
    }

    private void BarcodeChanged(object? sender, TextChangedEventArgs e) => ClearResults();

    private async void LookUpClicked(object? sender, EventArgs e) => await LookupAsync();

    private async void OnlineClicked(object? sender, EventArgs e) => await LookupAsync(searchOnline: true);

    private async Task LookupAsync(bool searchOnline = false, bool fromScan = false)
    {
        if (opening || !IsTopPage || lookup is not null)
            return;
        BarcodeInput.Unfocus();
        ClearResults();
        if (GlobalTradeItemNumber.Normalize(BarcodeInput.Text) is not string barcode)
        {
            ShowStatus("Enter a valid UPC, EAN or GTIN from the package.");
            return;
        }

        using var request = new CancellationTokenSource();
        lookup = request;
        resolvedBarcode = barcode;
        ShowStatus("Checking saved labels…");
        try
        {
            var products = await Task.Run(() => diary.ReadBarcodeProducts(barcode), request.Token);
            if (!IsCurrent(barcode) || request.IsCancellationRequested)
                return;

            saved = products;
            ShowResults();
            if (saved.Any(product => product.Source == ProductSource.OpenFoodFacts) || saved.Count > 0 && !searchOnline)
            {
                ShowStatus(null);
                return;
            }

            ShowStatus("Looking up this barcode in Open Food Facts…");
            var result = await Provider.FindAsync(barcode, request.Token);
            if (!IsCurrent(barcode) || request.IsCancellationRequested)
                return;
            preview = result.Product;
            ShowResults();
            ShowStatus(result.Status switch
            {
                ProductLookupStatus.NotFound => "Open Food Facts has no match for this barcode.",
                ProductLookupStatus.Incomplete => "The online product has incomplete nutrition. You can enter the package label.",
                ProductLookupStatus.Unavailable => "Open Food Facts is unavailable. Try again or enter the package label.",
                _ => null
            });
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsCurrent(barcode))
                ShowStatus("Saved labels could not load. Try the lookup again.");
        }
        finally
        {
            if (ReferenceEquals(lookup, request))
            {
                lookup = null;
                ShowResults();
                if (fromScan && !request.IsCancellationRequested && IsCurrent(barcode) && (saved.Count > 0 || preview is not null))
                    _ = Task.Run(PlayScanConfirmationAsync);
            }
        }
    }

    private async void ScanClicked(object? sender, EventArgs e) => await BeginScanAsync();

    internal async Task BeginScanAsync()
    {
        if (opening || !IsTopPage)
            return;
        BarcodeInput.Unfocus();
        if (!ZXing.Net.Maui.BarcodeScanning.IsSupported)
        {
            ShowStatus("This device can use the printed barcode number. Camera scanning is unavailable.");
            return;
        }

        opening = true;
        try
        {
            var permission = await Permissions.RequestAsync<Permissions.Camera>();
            if (!IsTopPage)
                return;
            if (permission != PermissionStatus.Granted)
            {
                ShowStatus("Allow camera access to scan, or enter the printed barcode above.");
                return;
            }

            await Navigation.PushAsync(new BarcodeCameraPage(UseScanAsync));
        }
        catch (FeatureNotSupportedException)
        {
            if (IsTopPage)
                ShowStatus("Enter the printed barcode to look up this product.");
        }
        finally
        {
            opening = false;
        }
    }

    private async Task UseScanAsync(string value)
    {
        BarcodeInput.Text = value;
        await LookupAsync(fromScan: true);
    }

    private static async Task PlayScanConfirmationAsync()
    {
        try
        {
            using var tone = new Android.Media.ToneGenerator(Android.Media.Stream.Music, 85);
            try
            {
                if (tone.StartTone(Android.Media.Tone.PropPrompt, 120))
                    await Task.Delay(170).ConfigureAwait(false);
            }
            finally { tone.Release(); }
        }
        catch (Java.Lang.RuntimeException) { }
    }

    private async void NewLabelClicked(object? sender, EventArgs e)
    {
        if (resolvedBarcode is string barcode)
            await OpenAsync(() => new ProductLabelPage(diary, barcode, null, changed => _ = ReloadAsync(barcode)));
    }

    private async void EditLabelClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: BarcodeMatch { CanEdit: true } match } && IsCurrent(match.Product.Barcode))
        {
            string barcode = match.Product.Barcode;
            await OpenAsync(() => new ProductLabelPage(diary, barcode, match.Product, changed => _ = ReloadAsync(barcode)));
        }
    }

    private async void ReviewClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: BarcodeMatch { CanReview: true } match } && IsCurrent(match.Product.Barcode))
            await OpenAsync(() => new ProductReviewPage(diary, match.Product, match.NeedsSave, () => _ = ReloadAsync(match.Product.Barcode)));
    }

    private async void LogClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: BarcodeMatch { CanLog: true } match } && IsCurrent(match.Product.Barcode))
            await OpenAsync(() => new EntryPage(diary, day, meal: meal, product: match.Product, destination: destination));
    }

    private async Task ReloadAsync(string barcode)
    {
        try
        {
            var products = await Task.Run(() => diary.ReadBarcodeProducts(barcode));
            if (!IsCurrent(barcode))
                return;
            saved = products;
            if (saved.Any(product => product.Source == ProductSource.OpenFoodFacts))
                preview = null;
            ShowResults();
            ShowStatus(null);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsCurrent(barcode))
                ShowStatus("Saved labels could not load. Try the lookup again.");
        }
    }

    private async Task OpenAsync(Func<ContentPage> createPage)
    {
        if (opening || !IsTopPage)
            return;

        opening = true;
        try { await Navigation.PushAsync(createPage()); }
        finally { opening = false; }
    }

    private void CancelLookup()
    {
        lookup?.Cancel();
        lookup = null;
    }

    private void ClearResults()
    {
        CancelLookup();
        resolvedBarcode = null;
        saved = [];
        preview = null;
        ShowResults();
        ShowStatus(null);
    }

    private void ShowResults()
    {
        var matches = saved.Select(product => new BarcodeMatch(product)).ToList();
        if (preview is not null)
            matches.Add(new BarcodeMatch(preview, NeedsSave: true));
        BindableLayout.SetItemsSource(Matches, matches);
        NewLabelButton.IsVisible = resolvedBarcode is not null && !saved.Any(product => product.Source == ProductSource.MyLabels);
        SearchOnlineButton.IsVisible = resolvedBarcode is not null && lookup is null && preview is null
            && !saved.Any(product => product.Source == ProductSource.OpenFoodFacts);
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
        if (text is not null)
            SemanticScreenReader.Default.Announce(text);
    }
}
