namespace CalorieContext.Mobile;

public partial class FoodSearchPage
{
    private CancellationTokenSource? usdaRequest;
    private string? usdaQuery;
    private FoodSearchResult[] usdaResults = [];

    private bool UsesUsdaOnline => scope == FoodScope.All && FoodSourcePicker.SelectedIndex == Sources.Length + 1;

    private void RefreshUsdaControls()
    {
        UsdaSearchControls.IsVisible = UsesUsdaOnline;
        BrandedShortcut.IsVisible = scope == FoodScope.All && FoodSourcePicker.SelectedIndex == 0;
        UsdaSearchButton.IsEnabled = usdaRequest is null && Query.Length > 0;
        if (scope == FoodScope.All)
            SearchBox.Placeholder = UsesOffline ? "Product, brand or FDC ID" : UsesUsdaOnline ? "Product or brand"
                : FoodSourcePicker.SelectedIndex == Sources.Length + 3 ? "Search saved labels" : "Search all foods";
    }

    private void ShowUsdaSearch(string query)
    {
        if (query == usdaQuery)
            ShowResults(usdaResults, usdaResults.Length == 0 ? "No USDA products match your search." : null);
        else
            ShowResults([], "Enter a product or brand, then tap Search USDA.");
    }

    private async void UsdaSettingsClicked(object? sender, EventArgs e) => await OpenPageAsync(() => new UsdaApiKeyPage());

    private async void OnlineSearchClicked(object? sender, EventArgs e)
    {
        if (!UsesUsdaOnline)
        {
            RememberSearch();
            SearchBox.Unfocus();
            return;
        }
        if (Query.Length == 0)
            return;
        if (new LabelSearch(Query).Barcode != null && !await PremiumAccess.RequireAsync(this, PremiumFeature.Barcode))
            return;
        await LookupUsdaAsync("Searching USDA Branded Foods…", async (key, token) =>
        {
            string query = Query;
            var search = await UsdaBrandedClient.Shared.SearchAsync(query, key, token);
            if (token.IsCancellationRequested)
                return;
            if (search.Value is { } matches)
            {
                usdaQuery = query;
                RememberSearch();
                usdaResults = matches.Select(food => new FoodSearchResult(food)).ToArray();
                ShowUsdaSearch(query);
            }
            else
                ShowUsdaStatus(UsdaError(search.Status));
        });
    }

    private Task OpenUsdaProductAsync(UsdaBrandedResult food) => LookupUsdaAsync("Loading the USDA product…", async (key, token) =>
    {
        var lookup = await UsdaBrandedClient.Shared.FindAsync(food.FdcId, key, token);
        if (token.IsCancellationRequested)
            return;
        if (lookup.Value is { } product)
            await OpenResultAsync(new FoodSearchResult(product));
        else
            ShowUsdaStatus(UsdaError(lookup.Status));
    });

    private async Task LookupUsdaAsync(string pendingText, Func<string, CancellationToken, Task> lookup)
    {
        if (!UsesUsdaOnline || opening || usdaRequest is not null)
            return;
        SearchBox.Unfocus();
        using var request = new CancellationTokenSource();
        usdaRequest = request;
        RefreshUsdaControls();
        ShowUsdaStatus(pendingText);
        try
        {
            string? key;
            try { key = await UsdaApiKeyPage.ReadKeyAsync(); }
            catch (Exception)
            {
                if (!request.IsCancellationRequested)
                    ShowUsdaStatus("The saved key could not be read. Open API key to save it again.");
                return;
            }
            if (request.IsCancellationRequested)
                return;
            if (string.IsNullOrWhiteSpace(key))
                ShowUsdaStatus("Add a FoodData Central API key to search USDA.");
            else
                await lookup(key, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(usdaRequest, request))
            {
                usdaRequest = null;
                RefreshUsdaControls();
            }
        }
    }

    private void CancelUsdaRequest()
    {
        catalogRequest?.Cancel();
        catalogRequest = null;
        packRequest?.Cancel();
        packRequest = null;
        var request = usdaRequest;
        usdaRequest = null;
        request?.Cancel();
    }

    private void ShowUsdaStatus(string text)
    {
        SearchStatus.Text = text;
        SearchStatus.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }

    private static string UsdaError(UsdaLookupStatus status) => status switch
    {
        UsdaLookupStatus.KeyRejected => "USDA rejected the API key. Check it in API key settings.",
        UsdaLookupStatus.RateLimited => "USDA's request limit was reached. Try again later.",
        UsdaLookupStatus.NotFound => "This product is no longer available from USDA.",
        _ => "USDA could not be reached. Check your connection or try again later."
    };
}
