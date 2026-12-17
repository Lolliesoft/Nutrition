using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record BarcodeMatch(SavedProduct? Product, UsdaBrandedResult? Usda = null, bool NeedsSave = false, BrandedVersion? Offline = null)
{
    public string Name => Product?.Name ?? Usda!.Name;
    public string Source => Product?.SourceName ?? ProductProvenance.Describe(ProductSource.UsdaBranded);
    public string? Brand => Product?.Brand ?? Usda?.Brand;
    public bool HasBrand => Brand is not null;
    public string Serving => Product is { } product ? $"{product.Serving} · {product.Energy}"
        : Usda?.Serving ?? "Serving size unavailable";
    public string? ManufacturingBadge => Product?.ManufacturingBadge;
    public bool HasCanadianManufacturing => Product?.HasCanadianManufacturing == true;
    public bool CanEdit => Product?.Source == ProductSource.MyLabels;
    public bool CanReview => Product?.Source == ProductSource.OpenFoodFacts || Usda is not null;
    public bool CanLog => Product is not null && !NeedsSave;
    public string ReviewText => NeedsSave ? "Review match" : "View label";
    internal string? Barcode => Product?.Barcode ?? Usda?.Barcode;
}

public partial class BarcodePage : ContentPage
{
    private static readonly OpenFoodFactsClient OpenFoodFacts = OpenFoodFactsClient.Create(AppInfo.Current.VersionString);
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private readonly Func<SavedProduct, RecipeIngredientPage>? ingredientPage;
    private string? resolvedBarcode;
    private IReadOnlyList<SavedProduct> saved = [];
    private SavedProduct? openFoodFactsMatch;
    private UsdaBrandedResult[] usdaMatches = [];
    private BrandedVersion[] offline = [];
    private bool showAllLabels;
    private CancellationTokenSource? lookup;
    private int barcodeVersion;
    private bool opening;
    private const string AutomaticKey = "automatic_barcode_online";
    private ScanMeal? scans;
    private bool discarding;

    internal BarcodePage(DiaryStore diary, DateOnly day, string? meal, EntryDestination destination,
        Func<SavedProduct, RecipeIngredientPage>? ingredientPage = null)
    {
        this.diary = diary;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        this.ingredientPage = ingredientPage;
        InitializeComponent();
        Automatic.IsToggled = Preferences.Default.Get(AutomaticKey, false);
        Automatic.Toggled += (_, args) =>
        {
            Preferences.Default.Set(AutomaticKey, args.Value);
            RefreshPrivacy();
        };
        RefreshPrivacy();
        Multiple.IsVisible = ingredientPage is null;
        if (ingredientPage is not null)
        {
            Title = "Ingredient barcode";
            DiaryContext.IsVisible = false;
            NewLabelButton.Text = "Scan or enter Nutrition Facts";
            return;
        }
        DiaryContext.Text = meal is null ? day.ToString("D") : $"{meal} · {day:D}";
        if (destination == EntryDestination.Draft)
            DiaryContext.Text = $"Draft for {DiaryContext.Text}";
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void RefreshPrivacy()
    {
        PrivacyHint.Text = Automatic.IsToggled
            ? "When no local label matches, send the barcode to Open Food Facts and, if you have a key, USDA."
            : "Search on this device. Only Search online sends the barcode to Open Food Facts and, if you have a key, USDA.";
    }

    private bool IsCurrent(string barcode) =>
        IsTopPage && resolvedBarcode == barcode && GlobalTradeItemNumber.Normalize(BarcodeInput.Text) == barcode;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        RefreshScans();
        if (resolvedBarcode is string barcode)
            await ReloadAsync(barcode);
    }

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
        var keepLocal = searchOnline && resolvedBarcode == GlobalTradeItemNumber.Normalize(BarcodeInput.Text) ? offline : [];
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
            offline = keepLocal;
            ShowResults();

            if (!searchOnline)
            {
                bool available = true;
                ShowStatus("Checking offline USDA labels…");
                try
                {
                    var local = await Task.Run(async () => (await DeviceBranded.OpenAsync(request.Token)).Barcode(barcode, request.Token),
                        request.Token);
                    if (!IsCurrent(barcode) || request.IsCancellationRequested) return;
                    offline = local;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    if (!IsCurrent(barcode) || request.IsCancellationRequested) return;
                    available = false;
                }
                if (!BarcodeLookup.UseNetwork(searchOnline, Automatic.IsToggled, HasMatches))
                {
                    ShowStatus(saved.Count > 0 ? "Saved labels first · Check the serving against your package."
                        : offline.Length > 0 ? "Offline USDA match · Check the date and serving against your package."
                        : available ? "No offline match. Enter the package label or search online once."
                        : "Offline catalog unavailable. Try again or search online once.");
                    return;
                }
            }
            ShowStatus("Looking up this barcode online…");
            var offRequest = OpenFoodFacts.FindAsync(barcode, request.Token);
            var usdaRequest = SearchUsdaAsync(barcode, request.Token);
            await Task.WhenAll(offRequest, usdaRequest);
            if (!IsCurrent(barcode) || request.IsCancellationRequested)
                return;

            var off = await offRequest;
            var usda = await usdaRequest;
            openFoodFactsMatch = off.Product;
            usdaMatches = usda?.Value ?? [];
            ShowResults();
            ShowStatus(OnlineStatus(off.Status, usda?.Status) ??
                (openFoodFactsMatch == null && usdaMatches.Length == 0 && HasMatches ? "No online match. Local results are still available." : null));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsCurrent(barcode))
                ShowStatus("Saved labels could not load. Try the lookup again.");
        }
        finally
        {
            if (FinishLookup(request) && fromScan && !request.IsCancellationRequested && IsCurrent(barcode) && HasMatches)
                _ = Task.Run(PlayScanConfirmationAsync);
        }
    }

    private bool HasMatches => offline.Length > 0 || saved.Count > 0 || openFoodFactsMatch is not null || usdaMatches.Length > 0;

    private static async Task<UsdaLookup<UsdaBrandedResult[]>?> SearchUsdaAsync(string barcode, CancellationToken token)
    {
        var key = await ReadUsdaKeyAsync();
        token.ThrowIfCancellationRequested();
        return key is null ? null : await UsdaBrandedClient.Shared.SearchBarcodeAsync(barcode, key, token);
    }

    private static async Task<string?> ReadUsdaKeyAsync()
    {
        try { return await UsdaApiKeyPage.ReadKeyAsync() is { Length: > 0 } key ? key : null; }
        catch (Exception) { return null; }
    }

    private string? OnlineStatus(ProductLookupStatus off, UsdaLookupStatus? usda)
    {
        string? openFoodFactsStatus = off switch
        {
            ProductLookupStatus.Incomplete => "Open Food Facts found a product with incomplete label information.",
            ProductLookupStatus.Unavailable => "Open Food Facts could not be reached.",
            _ => null
        };
        string? usdaStatus = usda is UsdaLookupStatus error and not (UsdaLookupStatus.Found or UsdaLookupStatus.NotFound)
            ? UsdaStatus(error) : null;
        if (openFoodFactsStatus is not null || usdaStatus is not null)
            return string.Join(" ", new[] { openFoodFactsStatus, usdaStatus }.OfType<string>());
        if (HasMatches)
            return null;
        return usda is null
            ? "No exact match. Add a key in Settings → USDA search to check newer USDA labels."
            : "No exact barcode match online. You can enter the package label.";
    }

    private static string UsdaStatus(UsdaLookupStatus status) => status switch
    {
        UsdaLookupStatus.KeyRejected => "USDA rejected the API key. Check it in Settings → USDA search.",
        UsdaLookupStatus.RateLimited => "USDA's request limit was reached. Try again later.",
        UsdaLookupStatus.NotFound => "This USDA label no longer matches the barcode.",
        _ => "USDA Branded could not be reached. Try again later."
    };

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
        if (resolvedBarcode is string barcode && IsCurrent(barcode))
            await OpenLabelAsync(barcode, null);
    }

    private async void EditLabelClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: BarcodeMatch { CanEdit: true, Product: { } product } } && IsCurrent(product.Key))
            await OpenLabelAsync(product.Key, product);
    }

    private Task OpenLabelAsync(string barcode, SavedProduct? product) =>
        OpenAsync(() => new ProductLabelPage(diary, barcode, product, ingredientPage is null ? null : ChoosePortionAsync));

    private async void ReviewClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: BarcodeMatch { CanReview: true, Barcode: string barcode } match } || !IsCurrent(barcode))
            return;
        if (match.Usda is { } usda)
            await OpenUsdaMatchAsync(usda, barcode);
        else if (match.Product is { } product)
            await OpenAsync(() => new ProductReviewPage(diary, product, match.NeedsSave));
    }

    private async Task OpenUsdaMatchAsync(UsdaBrandedResult match, string barcode)
    {
        if (lookup is not null || opening)
            return;
        using var request = new CancellationTokenSource();
        lookup = request;
        ShowResults();
        ShowStatus("Loading the USDA label…");
        SavedProduct? product = null;
        try
        {
            var key = await ReadUsdaKeyAsync();
            if (request.IsCancellationRequested || !IsCurrent(barcode))
                return;
            if (key is null)
            {
                ShowStatus("Add a FoodData Central API key in Settings → USDA search.");
                return;
            }
            var result = await UsdaBrandedClient.Shared.FindBarcodeProductAsync(match.FdcId, barcode, key, request.Token);
            if (request.IsCancellationRequested || !IsCurrent(barcode))
                return;
            product = result.Value;
            ShowStatus(product is null ? UsdaStatus(result.Status) : null);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally { FinishLookup(request); }

        if (product is not null && IsCurrent(barcode))
            await ChoosePortionAsync(product);
    }

    private async void LogClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: BarcodeMatch { CanLog: true, Product: { } product, Barcode: string barcode } match } button
            || !IsCurrent(barcode)) return;
        button.IsEnabled = false;
        try
        {
            if (match.Offline is { } label)
                product = await Task.Run(async () => (await DeviceBranded.OpenAsync()).Load(label));
            if (IsCurrent(barcode)) await ChoosePortionAsync(product);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (IsCurrent(barcode)) ShowStatus("The USDA label could not load. Please try again.");
        }
        finally { button.IsEnabled = true; }
    }

    private async Task ChoosePortionAsync(SavedProduct product)
    {
        if (scans is not { } list)
        {
            await OpenAsync(() => ingredientPage is { } create
                ? create(product) : new EntryPage(diary, day, meal: meal, product: product, destination: destination));
            return;
        }
        if (list.Contains(product) && !await DisplayAlertAsync("Barcode already in this meal",
            "You can edit the existing portion in Review or add another portion.", "Add another", "Cancel")) return;
        await OpenAsync(() => new EntryPage(diary, day, meal: list.Meal, product: product, destination: destination,
            scans: list, scanPortion: portion =>
            {
                list.Items.Add(portion);
                BarcodeInput.Text = "";
                RefreshScans();
            }));
    }

    private async void MultipleClicked(object? sender, EventArgs e)
    {
        if (scans == null)
        {
            scans = new(day, meal, destination);
            RefreshScans();
        }
        else if (scans.Items.Count == 0)
        {
            scans = null;
            RefreshScans();
        }
        else await OpenAsync(() => new ScanMealPage(diary, scans));
    }

    private void RefreshScans()
    {
        int count = scans?.Items.Count ?? 0;
        NavigationPage.SetHasBackButton(this, count == 0);
        Multiple.Text = scans == null ? "Scan several" : count == 0 ? "Single scan" : $"Review ({count})";
        ScanStatus.IsVisible = scans != null;
        DiscardScans.IsVisible = count > 0;
        ScanSummary.Text = count == 0 ? "Choose each portion, then review the meal before saving."
            : $"{scans!.Meal} · {Nutrition.FormatCalories(Nutrition.Total(scans.Entries()).Calories)} · Unsaved. Scan or enter the next code.";
    }

    protected override bool OnBackButtonPressed()
    {
        if (scans?.Items.Count is not > 0) return base.OnBackButtonPressed();
        DiscardClicked(this, EventArgs.Empty);
        return true;
    }

    private async void DiscardClicked(object? sender, EventArgs e)
    {
        if (discarding) return;
        discarding = true;
        try
        {
            if (await DisplayAlertAsync("Discard the scan list?", "No portions will be added.", "Discard", "Keep scanning"))
            {
                scans = null;
                RefreshScans();
            }
        }
        finally { discarding = false; }
    }

    private async Task ReloadAsync(string barcode)
    {
        int version = barcodeVersion;
        try
        {
            var products = await Task.Run(() => diary.ReadBarcodeProducts(barcode));
            if (!IsCurrent(barcode) || version != barcodeVersion || lookup is not null)
                return;
            bool changed = !saved.SequenceEqual(products);
            saved = products;
            ShowResults();
            if (changed)
                ShowStatus(null);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsCurrent(barcode) && version == barcodeVersion && lookup is null)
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
        var request = lookup;
        lookup = null;
        request?.Cancel();
    }

    private bool FinishLookup(CancellationTokenSource request)
    {
        if (!ReferenceEquals(lookup, request))
            return false;
        lookup = null;
        ShowResults();
        return true;
    }

    private void ClearResults()
    {
        CancelLookup();
        barcodeVersion++;
        resolvedBarcode = null;
        saved = [];
        offline = [];
        showAllLabels = false;
        openFoodFactsMatch = null;
        usdaMatches = [];
        ShowResults();
        ShowStatus(null);
    }

    private void VersionsClicked(object? sender, EventArgs e)
    {
        showAllLabels = !showAllLabels;
        ShowResults();
    }

    private void ShowResults()
    {
        var matches = saved.Select(product => new BarcodeMatch(product)).ToList();
        var versions = BarcodeLookup.OtherLabels(offline, saved, usdaMatches);
        int initial = saved.Count == 0 ? 1 : 0;
        VersionsButton.IsVisible = versions.Length > initial;
        VersionsButton.Text = showAllLabels ? "Hide other offline labels  ▴"
            : saved.Count == 0 ? $"Show all {versions.Length} offline labels  ▾" : $"Other offline labels ({versions.Length})  ▾";
        var visible = showAllLabels ? versions : versions.Take(initial);
        matches.AddRange(visible.Select(v => new BarcodeMatch(v.Product, Offline: v)));
        if (openFoodFactsMatch is not null && !saved.Any(product => product.Source == ProductSource.OpenFoodFacts))
            matches.Add(new BarcodeMatch(openFoodFactsMatch, NeedsSave: true));
        matches.AddRange(usdaMatches.Where(match => !saved.Any(product => product.Provenance.FdcId == match.FdcId))
            .Select(match => new BarcodeMatch(null, match, NeedsSave: true)));
        BindableLayout.SetItemsSource(Matches, matches);
        NewLabelButton.IsVisible = resolvedBarcode is not null && !saved.Any(product => product.Source == ProductSource.MyLabels);
        SearchOnlineButton.IsVisible = resolvedBarcode is not null && lookup is null;
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
        if (text is not null)
            SemanticScreenReader.Default.Announce(text);
    }
}
