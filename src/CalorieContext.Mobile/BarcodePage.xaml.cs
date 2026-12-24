using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record BarcodeMatch(SavedProduct? Product, UsdaBrandedResult? Usda = null, bool NeedsSave = false, BrandedVersion? Offline = null)
{
    public string Name => Product?.Name ?? Usda!.Name;
    public string Source => Product is { } product
        ? (Offline == null && !NeedsSave ? "Saved · " : "") + product.SourceName
            + (product.Provenance.FdcId is int id ? $" · FDC {id}" : "")
        : $"{ProductProvenance.Describe(ProductSource.UsdaBranded)} · FDC {Usda!.FdcId}";
    public string? Brand => Product?.Brand ?? Usda?.Brand;
    public bool HasBrand => Brand is not null;
    public string Serving => Product is { } product ? $"{product.Serving} · {product.Energy}"
        : Usda?.Serving ?? "Serving size unavailable";
    public string? ManufacturingBadge => Product?.ManufacturingBadge;
    public bool HasCanadianManufacturing => Product?.HasCanadianManufacturing == true;
    public bool CanEdit => Product?.Source == ProductSource.MyLabels;
    public bool CanReview => Product?.Source == ProductSource.OpenFoodFacts || Usda is not null;
    public bool CanLog => Product is not null && !NeedsSave;
    internal ScanDefaults? Previous { get; init; }
    internal bool Preferred { get; init; }
    public string? Memory => Previous == null || Product == null ? null :
        (Preferred ? "Last used · " : "Last portion · ") + Previous.DescribeFor(Product);
    public bool HasMemory => Previous != null && Product != null;
    public bool Quick { get; init; }
    public string QuickText => "Add " + (Previous?.Description ?? "1 serving");
    internal bool Pantry { get; init; }
    public string PortionAction => Pantry ? "Stock item" : Quick ? "Edit portion" : "Choose portion";
    public bool EditInRow => CanEdit && !Quick;
    public bool ReviewInRow => CanReview && !Quick;
    public bool EditBelow => CanEdit && Quick;
    public bool ReviewBelow => CanReview && Quick;
    public string ReviewText => Usda != null && Offline != null ? "View online" : NeedsSave ? "Review match" : "View label";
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
    private ScanMeal? scans;
    private ScanMeal? pending;
    private ScanUndo? lastUndo;
    private ScanDefaults[] defaults = [];
    private bool continuous;
    private string? lastCode;
    private bool discarding;

    private readonly FoodCatalog catalog;
    private bool resumeOnce;
    private readonly bool fromBuilder;
    private readonly bool pantry;

    internal BarcodePage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal, EntryDestination destination,
        Func<SavedProduct, RecipeIngredientPage>? ingredientPage = null, bool resume = false, ScanMeal? builder = null, bool pantry = false)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.pantry = pantry;
        fromBuilder = builder != null;
        scans = builder;
        resumeOnce = resume;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        this.ingredientPage = ingredientPage;
        InitializeComponent();
        Multiple.IsVisible = ingredientPage is null && !pantry;
        if (pantry)
        {
            Title = "Scan to stock";
            DiaryContext.Text = "Scan a package or enter its number to find a batch or add a new one.";
            NewLabelButton.Text = "Use barcode without a label";
            return;
        }
        if (ingredientPage is not null)
        {
            Title = "Ingredient barcode";
            DiaryContext.IsVisible = false;
            NewLabelButton.Text = "Scan or enter Nutrition Facts";
            return;
        }
        RefreshScans();
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    internal PremiumFeature? DestinationFeature => PremiumFeatures.ScanDestination(destination, pantry, ingredientPage != null);

    private bool IsCurrent(string barcode) =>
        IsTopPage && resolvedBarcode == barcode && GlobalTradeItemNumber.Normalize(BarcodeInput.Text) == barcode;

    private void CameraSettingsClicked(object? sender, EventArgs e) => AppInfo.Current.ShowSettingsUI();

    private async void CheckCameraOnReturn(object? sender, EventArgs args)
    {
        if (!CameraSettings.IsVisible && !continuous) return;
        var granted = await Permissions.CheckStatusAsync<Permissions.Camera>() == PermissionStatus.Granted;
        if (!IsTopPage) return;
        if (granted && CameraSettings.IsVisible)
        {
            CameraSettings.IsVisible = false;
            ShowStatus("Camera access allowed. Tap Scan with camera when ready.");
        }
        else if (!granted && continuous)
        {
            StopContinuous();
            CameraSettings.IsVisible = true;
            ShowStatus("Allow camera access in Settings, or enter the printed barcode above.");
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (DestinationFeature is { } feature && !PremiumAccess.Allows(feature)) return;
        if (Window is { } window) window.Resumed += CheckCameraOnReturn;
        if (CameraSettings.IsVisible && await Permissions.CheckStatusAsync<Permissions.Camera>() == PermissionStatus.Granted)
        {
            CameraSettings.IsVisible = false;
            ShowStatus("Camera access allowed. Tap Scan with camera when ready.");
        }
        if (!pantry && scans == null && ingredientPage == null)
        {
            try
            {
                (pending, lastUndo) = diary.ReadScanner(destination);
                if (resumeOnce)
                {
                    scans = pending;
                    pending = null;
                    resumeOnce = false;
                }
            }
            catch (Exception ex) when (ex is SqliteException or InvalidDataException)
            {
                ShowStatus("Couldn't load unfinished scans. Try reopening Barcode lookup.");
            }
        }
        RefreshScans();
        if (continuous && scans != null) StartContinuous();
        if (resolvedBarcode is string barcode)
            await ReloadAsync(barcode);
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= CheckCameraOnReturn;
        DetachCamera();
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
        if (DestinationFeature is { } feature && !await PremiumAccess.RequireAsync(this, feature)) return;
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
        ShowStatus("Checking labels…");
        try
        {
            // On Android, unfocusing alone can leave the keypad over Choose portion.
            // Keep invalid numbers editable and dismiss only for a valid lookup.
            if (!fromScan && BarcodeInput.Handler != null)
            {
                await BarcodeInput.HideSoftInputAsync(request.Token);
                if (!IsCurrent(barcode) || request.IsCancellationRequested) return;
                BarcodeInput.Unfocus();
            }
            var local = searchOnline ? null : ReadOfflineAsync(barcode, request.Token);
            var products = await Task.Run(() => diary.ReadBarcodeSelection(barcode, !pantry && ingredientPage == null), request.Token);
            if (!IsCurrent(barcode) || request.IsCancellationRequested)
                return;

            saved = products.Labels;
            defaults = products.Defaults;
            offline = keepLocal;
            if (local != null)
            {
                if (saved.Count > 0 && !local.IsCompleted) ShowResults();
                var found = await local;
                if (!IsCurrent(barcode) || request.IsCancellationRequested) return;
                offline = found ?? [];
                bool automatic = Preferences.Default.Get(BarcodeLookup.AutomaticKey, BarcodeLookup.AutomaticDefault);
                if (!BarcodeLookup.UseNetwork(searchOnline, automatic, HasMatches, found != null))
                {
                    int choices = saved.Count + BarcodeLookup.OtherLabels(offline, saved, []).Length;
                    ShowStatus(choices > 1 ? $"{choices} matches · Check the date and serving against your package."
                        : saved.Count > 0 ? "Check the serving against your package."
                        : offline.Length > 0 ? "Offline USDA match · Check the date and serving against your package."
                        : found != null ? "No offline match. Enter the package label or search online once."
                        : "Offline catalog unavailable. Try again or search online once.");
                    return;
                }
            }
            ShowResults();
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

    private static async Task<BrandedVersion[]?> ReadOfflineAsync(string barcode, CancellationToken token)
    {
        try
        {
            return await Task.Run(async () => (await DeviceBranded.OpenAsync(token)).Barcode(barcode, token), token);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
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

    private async void ScanClicked(object? sender, EventArgs e)
    {
        if (continuous) StopContinuous();
        else await BeginScanAsync(false);
    }

    internal async Task BeginScanAsync(bool automatic = true)
    {
        if (opening || !IsTopPage || selecting || automatic && pending != null)
            return;
        if (DestinationFeature is { } feature && !await PremiumAccess.RequireAsync(this, feature)) return;
        if (!ZXing.Net.Maui.BarcodeScanning.IsSupported)
        {
            ShowStatus("This device can use the printed barcode number. Camera scanning is unavailable.");
            return;
        }

        opening = true;
        try
        {
            if (BarcodeInput.Handler != null && BarcodeInput.IsFocused)
            {
                await BarcodeInput.HideSoftInputAsync(CancellationToken.None);
                if (!IsTopPage) return;
                BarcodeInput.Unfocus();
            }
            CameraSettings.IsVisible = false;
            var permission = await Permissions.RequestAsync<Permissions.Camera>();
            if (!IsTopPage || DestinationFeature is { } access && !await PremiumAccess.RequireAsync(this, access))
                return;
            if (permission != PermissionStatus.Granted)
            {
                CameraSettings.IsVisible = true;
                ShowStatus("Allow camera access in Settings, or enter the printed barcode above.");
                return;
            }

            if (scans != null)
            {
                continuous = true;
                lastCode = null;
                BarcodeInput.Text = "";
                StartContinuous();
            }
            else await Navigation.PushAsync(new BarcodeCameraPage(UseScanAsync));
        }
        catch (Exception error) when (error is FeatureNotSupportedException or PermissionException or Java.Lang.SecurityException)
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
        {
            if (pantry) await StockAsync(barcode, null);
            else await OpenLabelAsync(barcode, null);
        }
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
        if (lookup is not null || opening || selecting)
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
        => await SelectMatchAsync(sender, false);

    private async void QuickClicked(object? sender, EventArgs e)
        => await SelectMatchAsync(sender, true);

    private async Task SelectMatchAsync(object? sender, bool quick)
    {
        if (sender is not Button { CommandParameter: BarcodeMatch { CanLog: true, Product: { } product, Barcode: string barcode } match } button
            || !IsCurrent(barcode) || selecting || (quick && scans == null)) return;
        if (DestinationFeature is { } feature && !await PremiumAccess.RequireAsync(this, feature)) return;
        selecting = true;
        // A user can choose a local portion while an online review is pending.
        // A delayed response must not open a second portion or add another scan.
        if (lookup is not null)
        {
            CancelLookup();
            ShowStatus(null);
            ShowResults();
        }
        button.IsEnabled = false;
        var active = scans;
        int version = barcodeVersion;
        try
        {
            if (match.Offline is { } label)
                product = await Task.Run(async () => (await DeviceBranded.OpenAsync()).Load(label));
            if (!IsCurrent(barcode) || version != barcodeVersion || scans != active) return;
            if (quick && active != null)
            {
                if (!await ConfirmRepeatAsync(active, product) || active != scans || !IsCurrent(barcode)) return;
                var last = PreviousFor(product);
                AddScan(active, new(product, last?.Amount ?? 1, last?.Unit ?? PortionUnit.Servings));
            }
            else await ChoosePortionAsync(product);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or SqliteException)
        {
            if (IsCurrent(barcode)) ShowStatus("The portion could not be loaded or saved. Please try again.");
        }
        finally { button.IsEnabled = true; selecting = false; }
    }

    private bool selecting;
    private ScanDefaults? PreviousFor(SavedProduct product) => defaults.FirstOrDefault(item => item.Matches(product));

    private async Task<bool> ConfirmRepeatAsync(ScanMeal list, SavedProduct product)
    {
        if (!list.Contains(product)) return true;
        int index = list.Items.FindLastIndex(item => item.Product == product);
        if (index < 0 || list.Items[index].IncreaseServing(product) is not { } increased)
            return await DisplayAlertAsync("Barcode already in this meal",
                "Check the label and serving size. You can edit the existing portion in Review.", "Add separately", "Cancel");

        const string increase = "Increase by 1 serving", separate = "Add separately";
        string? choice = await DisplayActionSheetAsync($"{product.Name} · {list.Items[index].Entry(list.Day, list.Meal).PortionDescription}",
            "Cancel", null, increase, separate);
        if (scans != list || !IsTopPage) return false;
        if (choice == separate) return true;
        if (choice == increase)
        {
            var items = list.Items.ToArray();
            items[index] = increased;
            diary.UpdateScans(list, items);
            ResetAfterScan(increased);
        }
        return false;
    }

    private void AddScan(ScanMeal list, ScanPortion item)
    {
        diary.UpdateScans(list, [.. list.Items, item]);
        ResetAfterScan(item);
    }

    private void ResetAfterScan(ScanPortion item)
    {
        lastCode = item.Barcode;
        BarcodeInput.Text = "";
        RefreshScans();
        if (continuous && IsTopPage) StartContinuous();
        _ = Body.ScrollToAsync(0, 0, false);
    }

    private async Task ChoosePortionAsync(SavedProduct product)
    {
        if (pantry)
        {
            if (resolvedBarcode is string code) await StockAsync(code, product.Name);
            return;
        }
        if (scans is not { } list)
        {
            await OpenAsync(() => ingredientPage is { } create
                ? create(product) : new EntryPage(diary, day, meal: meal, product: product, destination: destination,
                    fromScanner: true, previousScan: PreviousFor(product)));
            return;
        }
        if (!await ConfirmRepeatAsync(list, product)) return;
        await OpenAsync(() => new EntryPage(diary, list.Day, meal: list.Meal, product: product, destination: destination,
            scans: list, previousScan: PreviousFor(product), scanPortion: portion => AddScan(list, portion)));
    }

    private async Task StockAsync(string barcode, string? name)
    {
        if (opening) return;
        opening = true;
        try
        {
            var batches = (await Task.Run(diary.ReadPantry)).Where(p => p.Barcode == barcode).ToArray();
            if (!IsCurrent(barcode)) return;
            PantryItem? selected = null;
            if (batches.Length > 0)
            {
                const string add = "Add a separate batch";
                var choices = batches.Select((p, i) => $"{i + 1}. {p.Name} · {p.Location} · {p.Display(p.Amount)}"
                    + (p.BestBefore.HasValue ? $" · {p.BestBefore:MMM d}" : "")).ToArray();
                var choice = await DisplayActionSheetAsync("Update stock or add a batch", "Cancel", null, [.. choices, add]);
                int index = Array.IndexOf(choices, choice);
                if (index < 0 && choice != add) return;
                if (index >= 0) selected = batches[index];
                name ??= batches[0].Name;
            }
            if (!IsCurrent(barcode)) return;
            await Navigation.PushAsync(new PantryItemPage(diary, MealPlanWeek.Containing(day), selected, barcode: barcode, packageName: name));
            Navigation.RemovePage(this);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            ShowStatus("Couldn’t load pantry batches. Try again.");
        }
        finally { opening = false; }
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
        if (DestinationFeature is { } feature && !await PremiumAccess.RequireAsync(this, feature)) return;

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
        defaults = [];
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
        var preferred = defaults.FirstOrDefault();
        var preferredOffline = versions.FirstOrDefault(v => preferred?.Matches(v.Product) == true);
        if (preferredOffline != null)
            versions = [preferredOffline, .. versions.Where(v => v != preferredOffline)];
        int initial = Math.Max(preferredOffline != null ? 1 : 0, 2 - saved.Count);
        int hidden = versions.Length - initial;
        VersionsButton.IsVisible = hidden > 0;
        VersionsButton.Text = showAllLabels ? "Hide other offline labels  ▴"
            : hidden == 1 ? "Show 1 more offline label  ▾" : $"Show {hidden} more offline labels  ▾";
        var visible = showAllLabels ? versions : versions.Take(initial);
        matches.AddRange(visible.Select(v => new BarcodeMatch(v.Product, Offline: v)));
        if (openFoodFactsMatch is not null && !saved.Any(product => product.Source == ProductSource.OpenFoodFacts))
            matches.Add(new BarcodeMatch(openFoodFactsMatch, NeedsSave: true));
        foreach (var hit in usdaMatches)
        {
            if (saved.Any(product => product.Provenance.FdcId == hit.FdcId)) continue;
            var local = offline.FirstOrDefault(version => BarcodeLookup.SameEdition(version, hit));
            matches.Add(new BarcodeMatch(local?.Product, hit, NeedsSave: local == null, Offline: local));
        }
        var rows = matches.Select(hit => hit.Product is not { } product ? hit : hit with
        {
            Pantry = pantry,
            Previous = PreviousFor(product),
            Preferred = preferred?.Matches(product) == true,
            Quick = scans != null && hit.CanLog
        }).OrderByDescending(hit => hit.Preferred).ToArray();
        BindableLayout.SetItemsSource(Matches, rows);
        Forget.IsVisible = defaults.Length != 0;
        UndoButton.IsVisible = lastUndo != null && scans == null && resolvedBarcode == null;
        if (continuous && resolvedBarcode != null && lookup == null)
            CameraHint.Text = HasMatches ? "Check the label or skip this code." : "No match. Try another code.";
        NewLabelButton.IsVisible = resolvedBarcode is not null && (pantry || !saved.Any(product => product.Source == ProductSource.MyLabels));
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
