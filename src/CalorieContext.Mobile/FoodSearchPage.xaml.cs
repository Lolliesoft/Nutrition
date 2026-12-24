using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Data.Sqlite;
using System.Globalization;

namespace CalorieContext.Mobile;

public partial class FoodSearchPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly entryDay;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private readonly DailyNavigation? mainNavigation;
    private readonly Action<RecipeIngredient>? ingredientSelected;
    private readonly bool scanPicker;
    private readonly ImportedLine? importedLine;
    private IReadOnlyList<DiaryEntry> recentFoods = [];
    private readonly Dictionary<FoodFavorite, DiaryEntry> recentByKey = [];
    private IReadOnlySet<FoodFavorite> libraryKeys = new HashSet<FoodFavorite>();
    private Task<(IReadOnlyList<SavedProduct> Products, IReadOnlyList<CustomFood> Custom)>? libraryTask;
    private bool libraryUnavailable;
    private IReadOnlyList<SavedProduct> savedProducts = [];
    private IReadOnlyList<CustomFood> customFoods = [];
    private IReadOnlySet<FoodFavorite> favorites = new HashSet<FoodFavorite>();
    private readonly HashSet<FoodFavorite> pendingFavorites = [];
    private int favoriteVersion;
    private bool recentUnavailable;
    private bool personalized;
    private FoodSuggestion[] suggestions = [];
    private bool initialized;
    private FoodScope scope = FoodScope.All;
    private int searchVersion;
    private CancellationTokenSource? catalogRequest;
    private int appearanceVersion;
    private bool opening;
    private enum FoodScope { Recent, All, Favorites, Custom }
    private static readonly CatalogSource[] Sources = Enum.GetValues<CatalogSource>();
    private static readonly string[] SourceIds = ["all", .. Sources.Select(s => s.ToString()), "usda-online", "branded", "saved"];

    internal FoodSearchPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal = null,
        EntryDestination destination = EntryDestination.Diary, DailyNavigation? mainNavigation = null,
        Action<RecipeIngredient>? ingredientSelected = null, ImportedLine? importedLine = null, bool scanPicker = false, ScanMeal? builder = null)
    {
        this.diary = diary;
        this.catalog = catalog;
        entryDay = day;
        this.meal = meal;
        this.destination = destination;
        this.mainNavigation = mainNavigation;
        this.builder = builder;
        this.ingredientSelected = builder == null ? ingredientSelected : AddPortion;
        this.scanPicker = builder != null || scanPicker;
        this.importedLine = importedLine;
        InitializeComponent();
        FoodScans.IsVisible = CanLogHere;
        PickerBarcode.IsVisible = !CanLogHere;
        quickMeal = meal ?? Preferences.Default.Get(QuickMealPreference, "");
        if (!DiaryEntry.Meals.Contains(quickMeal) && meal == null) quickMeal = "";
        FoodSourcePicker.ItemsSource = new[] { "All sources" }.Concat(Sources.Select(source => source.Label()))
            .Append(UsdaBrandedClient.SourceOption).Append(BrandedCatalog.SourceOption).Append("Saved labels").ToArray();
        FoodSourcePicker.SelectedIndex = PreferredSource();
        if (builder != null)
        {
            Title = "Choose foods";
            ToolbarItems.Remove(RecipesAction);
            ToolbarItems.Remove(ProblemFoodsAction);
            FoodActions.IsVisible = false;
            BuilderTray.IsVisible = true;
        }
        else if (ingredientSelected is not null)
        {
            Title = scanPicker ? "Add food to scan list" : "Choose ingredient";
            if (importedLine is not null)
            {
                SearchBox.Text = importedLine.Query;
                LoggingContext.Text = importedLine.Original;
                LoggingContext.IsVisible = true;
            }
            ToolbarItems.Remove(RecipesAction);
            ToolbarItems.Remove(ProblemFoodsAction);
            FoodActions.IsVisible = RecentButton.IsVisible = false;
            FoodScopes.ColumnDefinitions.RemoveAt(1);
            Grid.SetColumn(FavoritesButton, 1);
            Grid.SetColumn(CustomButton, 2);
        }
        ShowLoggingContext();
    }

    private DateOnly Day => mainNavigation?.Day ?? entryDay;

    internal void ShowLoggingContext()
    {
        if (CanLogHere)
        {
            if (receipt?.Day != Day) receipt = null;
            RefreshFoodTools();
            LoggingContext.IsVisible = false;
            QuickMealButton.IsVisible = HistoryButton.IsVisible = true;
            QuickMealButton.Text = $"{Day:MMM d} · {(quickMeal.Length > 0 ? quickMeal : "Choose meal")} ▾";
            return;
        }
        if (ingredientSelected is not null)
            return;
        var day = Day;
        LoggingContext.Text = meal is not null ? $"{meal} · {day.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)}"
            : day != DailyNavigation.Today ? day.ToString("D", CultureInfo.CurrentCulture) : null;
        if (destination == EntryDestination.Draft)
        {
            Title = "Add food to plan";
            LoggingContext.Text = $"Draft for {LoggingContext.Text ?? day.ToString("D", CultureInfo.CurrentCulture)}";
        }
        else if (mainNavigation is not null)
        {
            LoggingContext.Text = $"Logging for {day:D}";
        }
        LoggingContext.IsVisible = LoggingContext.Text is not null;
    }

    private string Query => SearchBox.Text?.Trim() ?? string.Empty;

    private void SetRecentFoods(IReadOnlyList<DiaryEntry> entries)
    {
        recentFoods = entries;
        recentByKey.Clear();
        foreach (var entry in entries)
            if (FoodFavorite.ForEntry(entry) is { } key)
                recentByKey.TryAdd(key, entry); // newest first
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ShowLoggingContext();
        int request = ++appearanceVersion;
        discoveryTask = null;
        libraryTask = null;
        libraryUnavailable = false;
        savedProducts = [];
        customFoods = [];
        recentSearches = FoodSearchHistory.Read(Preferences.Default.Get(HistoryPreference, ""));
        RefreshBuilder();
        int favoriteRequest = favoriteVersion;
        var through = Day < DailyNavigation.Today ? Day : DailyNavigation.Today;
        var selectedMeal = ChosenMeal;
        var pendingReceipt = receipt;
        try
        {
            var (recent, keys, starred, ranked, preferences, logged) = await Task.Run(() =>
            {
                var stars = diary.ReadFoodFavorites();
                var history = ingredientSelected is null || builder != null ? diary.ReadRecentFoods() : Array.Empty<DiaryEntry>();
                var rankedFoods = history.Count == 0 || !personalized ? [] : diary.ReadSuggestions(through, selectedMeal, stars);
                var logged = pendingReceipt == null ? null : diary.ReadDay(pendingReceipt.Day);
                var available = ingredientSelected is null || builder != null ? diary.ReadLibraryKeys() : new HashSet<FoodFavorite>();
                return (history, available, stars, rankedFoods, diary.ReadFoodPreferences(), logged);
            });
            if (request != appearanceVersion)
                return;
            SetRecentFoods(recent);
            libraryKeys = keys;
            if (pendingReceipt != null && receipt == pendingReceipt && logged != null)
            {
                if (pendingReceipt.Generation != diary.EntryGeneration || !pendingReceipt.CanUndo(logged)) receipt = null;
                else UpdateMealTotal(logged, pendingReceipt.Meal);
            }
            foodPreferences = preferences;
            suggestions = ranked;
            if (favoriteRequest == favoriteVersion)
                favorites = starred;
            recentUnavailable = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != appearanceVersion)
                return;
            SetRecentFoods([]);
            libraryKeys = new HashSet<FoodFavorite>();
            suggestions = [];
            favorites = new HashSet<FoodFavorite>();
            recentUnavailable = true;
        }
        if (!initialized)
        {
            // Open the catalogue even with history. Keep the chosen tab when returning from a food.
            SetScope(FoodScope.All);
            initialized = true;
        }
        await RefreshResultsAsync();
    }

    protected override void OnDisappearing()
    {
        appearanceVersion++;
        searchVersion++;
        CancelUsdaRequest();
        base.OnDisappearing();
    }

    private async void QueryChanged(object? sender, TextChangedEventArgs e)
    {
        if (initialized && !settingPhotoQuery)
            await RefreshResultsAsync(typing: true);
    }

    private async void RecentOrderClicked(object? sender, EventArgs e)
    {
        personalized = sender == ForYou;
        if (personalized)
        {
            int request = ++appearanceVersion;
            var through = Day < DailyNavigation.Today ? Day : DailyNavigation.Today;
            try
            {
                var selectedMeal = ChosenMeal;
                var ranked = await Task.Run(() => diary.ReadSuggestions(through, selectedMeal, favorites));
                if (request != appearanceVersion) return;
                suggestions = ranked;
            }
            catch (Exception ex) when (ex is SqliteException or InvalidDataException)
            {
                if (request != appearanceVersion) return;
                personalized = false;
                await DisplayAlertAsync("For you", "Couldn’t read your diary. Try again.", "OK");
            }
        }
        await RefreshResultsAsync();
    }

    private async void RecentClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.Recent);

    private async void AllFoodsClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.All);

    private async void FavoritesClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.Favorites);

    private async void CustomClicked(object? sender, EventArgs e) => await ChangeScopeAsync(FoodScope.Custom);

    private async void SavedLabelsClicked(object? sender, EventArgs e)
    {
        if (!initialized) return;
        if (scope != FoodScope.All) SetScope(FoodScope.All);
        if (FoodSourcePicker.SelectedIndex != Sources.Length + 3)
            FoodSourcePicker.SelectedIndex = Sources.Length + 3;
        else await RefreshResultsAsync();
    }

    private async void SourceFilterChanged(object? sender, EventArgs e)
    {
        if (initialized && !settingPhotoQuery && scope == FoodScope.All)
        {
            int index = FoodSourcePicker.SelectedIndex;
            if (ingredientSelected == null && index >= 0 && index < SourceIds.Length)
                Preferences.Default.Set(SourcePreference, SourceIds[index]);
            Results.ItemsSource = null;
            await RefreshResultsAsync();
        }
    }

    private async Task ChangeScopeAsync(FoodScope selected)
    {
        if (!initialized || scope == selected)
            return;

        SetScope(selected);
        Results.ItemsSource = null;
        await RefreshResultsAsync();
    }

    private void SetScope(FoodScope selected)
    {
        organizing = false;
        scope = selected;
        SetScopeButton(RecentButton, FoodScope.Recent, "Recent foods");
        SetScopeButton(AllFoodsButton, FoodScope.All, "All foods");
        SetScopeButton(FavoritesButton, FoodScope.Favorites, "Favorites");
        SetScopeButton(CustomButton, FoodScope.Custom, "Custom Foods");
        ManualButton.IsVisible = scope != FoodScope.Custom;
        CreateCustomButton.IsVisible = scope == FoodScope.Custom;
        FoodSourcePicker.IsVisible = scope == FoodScope.All;
        SearchBox.Placeholder = scope switch
        {
            FoodScope.Recent => "Search recent foods",
            FoodScope.Favorites => "Search favorites",
            FoodScope.Custom => "Search Custom Foods",
            _ => "Search all foods"
        };
    }

    private void SetScopeButton(Button button, FoodScope selected, string label)
    {
        button.Style = (Style)Resources[scope == selected ? "SelectedFoodScope" : "FoodScope"];
        SemanticProperties.SetDescription(button, scope == selected ? label + ", selected" : label);
    }

    private async Task RefreshResultsAsync(bool typing = false)
    {
        CancelUsdaRequest();
        int request = ++searchVersion;
        var query = Query;
        RefreshUsdaControls();
        RefreshComparisonControls();
        RefreshFoodTools();
        if (scope != FoodScope.All || string.IsNullOrEmpty(query) || comparing) UpdateShortcuts([]);
        RecentOrder.IsVisible = scope == FoodScope.Recent;
        // Pasting a UPC into All also searches the offline barcode index. Avoid
        // interrupting a person mid-keystroke with an automatic Premium page.
        var search = new LabelSearch(query);
        if (scope == FoodScope.All && search.Barcode != null &&
            !PremiumAccess.Allows(PremiumFeature.Barcode))
        {
            ShowResults([], "Barcode lookup requires Premium. Search by name or brand, or tap Barcode to see plans.");
            return;
        }
        // Share the first library read across keystrokes, but never carry it across
        // appearances. A saved label may have been edited on the previous page.
        int sourceIndex = FoodSourcePicker.SelectedIndex;
        bool catalogOnly = scope == FoodScope.All && sourceIndex > 0 && sourceIndex <= Sources.Length;
        if (scope != FoodScope.Recent && !UsesUsdaOnline && !catalogOnly)
        {
            var library = libraryTask ??= Task.Run(diary.ReadSearchLibrary);
            if (!library.IsCompleted)
            {
                Results.ItemsSource = null;
                SearchStatus.Text = "Loading saved foods…";
                SearchStatus.IsVisible = true;
            }
            try
            {
                var loaded = await library;
                if (request != searchVersion || library != libraryTask) return;
                (savedProducts, customFoods) = loaded;
                libraryUnavailable = false;
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                if (request != searchVersion || library != libraryTask) return;
                libraryTask = null;
                libraryUnavailable = true;
            }
        }
        if (UsesOffline)
        {
            await SearchPackAsync(query, request);
            return;
        }
        if (UsesUsdaOnline)
        {
            ShowUsdaSearch(query);
            return;
        }
        if (scope == FoodScope.Recent)
        {
            ByDate.Style = (Style)Resources[personalized ? "FoodScope" : "SelectedFoodScope"];
            ForYou.Style = (Style)Resources[personalized ? "SelectedFoodScope" : "FoodScope"];
            if (personalized)
            {
                var picks = FoodSearchHistory.Matches(suggestions, query, p => p.Food)
                    .Take(30).Select(p => new FoodSearchResult(p.Food) { Source = $"{p.Reason} · {p.Food.SourceName ?? "Manual"}" }).ToArray();
                ShowResults(picks, picks.Length == 0 ? "No suggestions yet. Try Latest or All."
                    : $"Last 30 days{(ChosenMeal == null ? "" : $" · {ChosenMeal} first")} · Problem Foods excluded");
                return;
            }
            var results = FoodSearchHistory.Matches(recentFoods, query, entry => entry)
                .Select(entry => new FoodSearchResult(entry)).ToArray();
            string empty = recentUnavailable ? "Recent foods could not load."
                : recentFoods.Count == 0 ? "Foods you log will appear here."
                : "No recent foods match. Try All foods.";
            ShowResults(results, results.Length == 0 ? empty : null);
            return;
        }

        bool settling = typing && query.Length != 0 && !search.IsCode;
        if (settling && scope != FoodScope.Custom)
        {
            // Stop the previous lookup immediately and make stale results untappable.
            Results.ItemsSource = null;
            UpdateShortcuts([]);
            SearchStatus.Text = "Searching foods…";
            SearchStatus.IsVisible = true;
            await Task.Delay(160);
            if (request != searchVersion) return;
        }
        var searchWords = FoodCatalog.SearchWords(query);
        bool starred = scope == FoodScope.Favorites;
        CatalogSource? selectedSource = catalogOnly ? Sources[sourceIndex - 1] : null;
        var custom = customFoods.Where(food => FoodCatalog.MatchesWords(food.Name, searchWords)
            && (!starred || favorites.Contains(FoodFavorite.ForCustom(food.Id)))).Select(food => new FoodSearchResult(food));
        if (scope == FoodScope.Custom)
        {
            var results = custom.ToArray();
            string empty = libraryUnavailable ? "Custom Foods could not load."
                : customFoods.Count == 0 ? "Create a custom food to use it again." : "No custom foods match your search.";
            ShowResults(results, results.Length == 0 ? empty : null);
            return;
        }

        var packages = savedProducts.Where(product => search.Matches(product) && (!starred || favorites.Contains(product.Favorite)))
            .Select(product => new FoodSearchResult(product));
        // Codes have a direct index. Avoid opening four unrelated name catalogs.
        if (!starred && sourceIndex == 0 && search.IsCode)
        {
            await SearchPackAsync(query, request, packages.ToArray());
            return;
        }
        FoodDiscovery? discovery = null;
        if (!starred && !search.IsCode && query.Length != 0 && ingredientSelected == null)
        {
            Results.ItemsSource = null;
            SearchStatus.Text = "Searching foods…";
            SearchStatus.IsVisible = true;
            var pending = discoveryTask ??= LoadDiscoveryAsync();
            if (!pending.IsCompleted) UpdateShortcuts([]);
            discovery = await pending;
            if (request != searchVersion) return;
        }
        var strength = FoodCatalog.MatchStrength(query);
        IEnumerable<FoodSearchResult> Ranked(IEnumerable<FoodSearchResult> rows) =>
            starred || query.Length == 0 || search.IsCode || ingredientSelected != null ? rows
                : rows.OrderByDescending(r => strength(r.Name)).ThenByDescending(r => discovery?.Interest(r.LibraryKey));
        if (scope == FoodScope.All && sourceIndex == Sources.Length + 3)
        {
            var labels = Ranked(packages.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
            ShowResults(labels, labels.Length > 0 ? "Open a label to review other editions for its barcode."
                : libraryUnavailable ? "Saved labels could not load." : savedProducts.Count == 0
                ? "Choose Save to Foods on a package label to keep a copy here." : "No saved labels match.");
            return;
        }
        int limit = starred ? int.MaxValue : searchWords.Length == 0 ? 4 : 30;
        var local = selectedSource.HasValue ? [] : Ranked(custom).Take(limit).Concat(Ranked(packages).Take(limit)).ToArray();
        bool includeBranded = !starred && sourceIndex == 0 && search.IncludeInAll;
        FoodSearchResult[] ordered;
        using var lookup = catalogRequest = new CancellationTokenSource();
        try
        {
            var matches = starred ? await catalog.GetByIdsAsync(FavoriteCatalogIds(), lookup.Token)
                : await catalog.SearchAsync(query, selectedSource, lookup.Token, discovery);
            if (request != searchVersion) return;
            var catalogMatches = starred ? matches.Where(food => FoodCatalog.MatchesWords(food.Name, searchWords)) : matches;
            var results = local.Concat(catalogMatches.Select(food => new FoodSearchResult(food)));
            ordered = starred ? results.Where(r => InCollection(r.LibraryKey))
                .OrderByDescending(r => foodPreferences.For(r.LibraryKey).Pinned)
                .ThenBy(result => result.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
                : Ranked(results).ToArray();
        }
        catch (OperationCanceledException) when (lookup.IsCancellationRequested) { return; }
        catch (IOException)
        {
            if (request != searchVersion) return;
            if (!includeBranded)
            {
                ShowResults(local, "The food catalogs could not load.");
                return;
            }
            ordered = local;
        }
        finally
        {
            if (catalogRequest == lookup) catalogRequest = null;
        }
        if (includeBranded)
            await SearchPackAsync(query, request, ordered, settling);
        else
            ShowResults(ordered, ordered.Length != 0 ? null : !starred ? "No foods match your search."
                : recentUnavailable || libraryUnavailable ? "Favorites could not load." : FavoritesEmptyMessage());
    }

    private HashSet<int> FavoriteCatalogIds()
    {
        var ids = new HashSet<int>();
        foreach (var favorite in favorites)
            if (favorite.Source == FavoriteSource.Usda && int.TryParse(favorite.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                ids.Add(id);
        return ids;
    }

    private void ShowResults(FoodSearchResult[] results, string? status)
    {
        UpdateShortcuts(results);
        foreach (var result in results)
        {
            var key = result.LibraryKey;
            if (result.Recent != null && key is { Source: not FavoriteSource.Usda } id && !libraryKeys.Contains(id))
                key = null;
            result.FavoriteKey = key;
            SetQuickPortion(result);
            result.BuilderChoice = builder != null && result.AsIngredient() != null;
            result.MarkBuilderChoice(IsSelected(result));
            result.IsComparisonChoice = comparing && (result.Offline != null || result.AsChoice() != null);
            result.SetCompared(key != null && comparisonFoods.Any(food => food.Key == key));
            result.SetFavorite(key is { } favorite && favorites.Contains(favorite));
        }
        var items = new ObservableCollection<FoodSearchResult>(scope == FoodScope.Favorites
            ? results.Where(result => result.IsFavorite) : results);
        Results.ItemsSource = items;
        if (scope == FoodScope.Favorites && items.Count == 0 && status is null)
            status = FavoritesEmptyMessage();
        SearchStatus.Text = status;
        SearchStatus.IsVisible = status is not null;
    }

    private string FavoritesEmptyMessage() => favorites.Count == 0
        ? "Tap a star to add a food to Favorites." : "No favorites match your search.";

    private async void FavoriteClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: FoodSearchResult { FavoriteKey: { } key } } || !pendingFavorites.Add(key))
            return;

        bool starred = !favorites.Contains(key);
        try
        {
            await Task.Run(() => diary.SetFoodFavorite(key, starred));
            favoriteVersion++;
            var updated = new HashSet<FoodFavorite>(favorites);
            if (starred)
                updated.Add(key);
            else
                updated.Remove(key);
            favorites = updated;
            discoveryTask = null;
            if (Results.ItemsSource is not ObservableCollection<FoodSearchResult> items)
                return;
            foreach (var item in items.Where(item => item.FavoriteKey == key).ToArray())
            {
                item.SetFavorite(starred);
                if (!starred && scope == FoodScope.Favorites)
                    items.Remove(item);
            }
            if (scope == FoodScope.Favorites && items.Count == 0)
            {
                SearchStatus.Text = FavoritesEmptyMessage();
                SearchStatus.IsVisible = true;
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Favorite could not be updated",
                error is InvalidDataException ? error.Message : "Try again.", "OK");
        }
        finally
        {
            pendingFavorites.Remove(key);
        }
    }

    private async void FoodTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not FoodSearchResult result)
            return;
        if (organizing && result.FavoriteKey is { } key)
        {
            await OrganizeFoodAsync(key, result.Name);
            return;
        }
        RememberSearch();
        if (result.Offline is { } group)
            await OpenPackedProductAsync(group);
        else if (comparing)
            ToggleComparisonFood(result);
        else if (result.Usda is { } branded)
            await OpenUsdaProductAsync(branded);
        else
            await OpenResultAsync(result);
    }

    private Task OpenResultAsync(FoodSearchResult result)
    {
        if (ingredientSelected is null)
            return OpenEntryAsync(result.Catalog, result.Recent, result.Product, result.Custom, result.QuickPortion);
        return result.AsIngredient() is { } ingredient ? OpenPageAsync(() => CreateIngredientPage(ingredient, result.Catalog)) : Task.CompletedTask;
    }

    private RecipeIngredientPage CreateIngredientPage(RecipeIngredient ingredient, CatalogFood? catalogFood = null) => new(ingredient, selected =>
    {
        if (selected is not null)
            ingredientSelected?.Invoke(selected);
    }, pickerPage: builder == null ? this : null, importedLine: importedLine, catalogFood: catalogFood, scanPicker: scanPicker);

    private async void RecipesClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new RecipeLibraryPage(diary, catalog, Day, ChosenMeal, destination), PremiumFeature.Recipes);

    private async void ProblemFoodsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new ProblemFoodsPage(diary));

    private async void ManualFoodClicked(object? sender, EventArgs e) => await OpenEntryAsync(null);

    private async void ScanLabelClicked(object? sender, EventArgs e)
    {
        if (opening || !CanLogHere) return;
        var entry = new EntryPage(diary, Day, meal: ChosenMeal, destination: destination);
        await OpenPageAsync(() => entry);
        if (Navigation.NavigationStack.LastOrDefault() == entry) await entry.StartLabelScanAsync();
    }

    private async void CreateCustomClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new EntryPage(diary, Day, customEditor: true));

    private async void SavedMealsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SavedMealsPage(diary, catalog, Day, ChosenMeal, destination), PremiumFeature.Meals);

    private async void BarcodeClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new BarcodePage(diary, catalog, Day, ChosenMeal, destination,
            ingredientSelected is null || builder != null ? null : product => CreateIngredientPage(product.ForRecipe()), builder: builder),
            PremiumFeatures.ScanDestination(destination, ingredient: ingredientSelected != null && builder == null));

    private Task OpenEntryAsync(CatalogFood? food, DiaryEntry? recent = null, SavedProduct? product = null, CustomFood? custom = null, RecipeIngredient? portion = null) =>
        OpenPageAsync(() => new EntryPage(diary, Day, food, recent: recent, meal: ChosenMeal, product: product, destination: destination, custom: custom, preferredPortion: portion));

    private async Task OpenPageAsync(Func<ContentPage> createPage, PremiumFeature? feature = null)
    {
        if (opening)
            return;

        opening = true;
        SearchBox.Unfocus();
        try
        {
            if (await PremiumAccess.RequireAsync(this, feature ?? PremiumFeature.Diary))
                await Navigation.PushAsync(createPage());
        }
        finally
        {
            opening = false;
        }
    }
}

internal sealed record FoodSearchResult(string Name, string Portion, string Energy, string Source,
    CatalogFood? Catalog, DiaryEntry? Recent, SavedProduct? Product, CustomFood? Custom) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    internal UsdaBrandedResult? Usda { get; init; }
    internal BrandedHit? Offline { get; init; }
    internal FoodFavorite? LibraryKey => Catalog is { } food ? FoodFavorite.ForCatalog(food.Id)
        : Custom is { } custom ? FoodFavorite.ForCustom(custom.Id)
        : Product is { } product ? product.Favorite : FoodFavorite.ForEntry(Recent);

    internal FoodSearchResult(BrandedHit hit) : this(hit.Name,
        hit.Labels.Count > 1 ? $"{hit.Labels.Count} labels · choose version" : "Review label", "",
        WithBrand(hit.Brand, BrandedCatalog.SourceOption), null, null, null, null) => Offline = hit;
    internal FoodFavorite? FavoriteKey { get; set; }
    internal RecipeIngredient? QuickPortion { get; set; }
    public bool CanQuickLog => QuickPortion != null;
    public bool CanSetPortion => CanQuickLog;
    public bool PlainPortion => !CanSetPortion;
    public string PortionHint => $"Choose a portion for {Name}, {PortionText}";
    public string QuickDescription => $"Log {Name}, {QuickPortion?.Portion}";
    public string DisplayEnergy => QuickPortion?.Energy ?? Energy;
    internal void PreviewOnce(RecipeIngredient portion, string prefix = "")
    {
        QuickPortion = portion;
        PortionText = prefix + portion.Portion + " ▾";
        foreach (var name in new[] { nameof(PortionText), nameof(DisplayEnergy), nameof(PortionHint), nameof(QuickDescription) })
            PropertyChanged?.Invoke(this, new(name));
    }
    public string PortionText { get; internal set; } = "";
    public string DisplayName { get; internal set; } = Name;
    public string DisplaySource { get; internal set; } = Source;
    public bool CanFavorite => FavoriteKey.HasValue && !IsComparisonChoice && !BuilderChoice;
    public bool BuilderChoice { get; internal set; }
    private bool selectedForMeal;
    public string BuilderMark => selectedForMeal ? "✓" : "+";
    public string BuilderDescription => selectedForMeal ? $"Remove {Name}, {Portion}" : $"Add {Name}, {Portion}";
    internal void MarkBuilderChoice(bool selected)
    {
        if (selected == selectedForMeal) return;
        selectedForMeal = selected;
        PropertyChanged?.Invoke(this, new(nameof(BuilderMark)));
        PropertyChanged?.Invoke(this, new(nameof(BuilderDescription)));
    }
    public bool IsFavorite { get; private set; }
    public string FavoriteStar => IsFavorite ? "★" : "☆";
    public string FavoriteDescription => IsFavorite ? $"Remove {Name} from Favorites" : $"Add {Name} to Favorites";
    public bool IsComparisonChoice { get; internal set; }
    private bool isCompared;
    public string ComparisonMark => isCompared ? "✓" : "+";
    public string ComparisonDescription => isCompared ? $"Remove {Name}, {Source}, from comparison" : $"Compare {Name}, {Source}";

    internal void SetCompared(bool selected)
    {
        if (isCompared == selected)
            return;
        isCompared = selected;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ComparisonMark)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ComparisonDescription)));
    }

    internal void SetFavorite(bool starred)
    {
        if (IsFavorite == starred)
            return;
        IsFavorite = starred;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteStar)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteDescription)));
    }

    internal FoodSearchResult(CatalogFood food) : this(food.Name, "Per 100 g",
        Nutrition.FormatCalories(food.Per100Grams.Calories), food.Source.Label(), food, null, null, null) { }

    internal FoodSearchResult(DiaryEntry entry) : this(entry.Name,
        entry.PortionDescription is string portion ? $"Last portion · {portion}" : "Last logged portion",
        entry.Energy, WithBrand(entry.Nutrition.Details.ProductSource?.Brand, entry.SourceName ?? "Diary entry"), null, entry, null, null) { }

    internal FoodSearchResult(SavedProduct product) : this(product.Name, product.Serving,
        product.Energy, WithBrand(product.Brand, product.SourceName), null, null, product, null) { }

    internal FoodSearchResult(UsdaBrandedResult food) : this(food.Name, food.Serving ?? "", "",
        WithBrand(food.Brand, ProductProvenance.Describe(ProductSource.UsdaBranded)), null, null, null, null) => Usda = food;

    internal FoodSearchResult(CustomFood food) : this(food.Name, food.Serving,
        Nutrition.FormatCalories(food.PerServing.Calories), "Custom Foods", null, null, null, food) { }

    private static string WithBrand(string? brand, string source) => string.IsNullOrWhiteSpace(brand) ? source : $"{brand} · {source}";

    internal FoodChoice? AsChoice() => Catalog != null ? new(Catalog) : Custom != null ? new(Custom)
        : Product != null ? new(Product) : null;

    internal RecipeIngredient? AsIngredient()
    {
        if (Catalog is { } food)
            return new(food.Name, 100, null, food.Id, food.Per100Grams);
        if (Product is { } product)
            return product.ForRecipe();
        if (Recent != null) return ScanPortion.Ingredient(Recent);
        return Custom?.ForRecipe();
    }
}
