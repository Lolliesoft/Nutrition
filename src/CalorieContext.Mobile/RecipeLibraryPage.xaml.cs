using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class RecipeCard(Recipe recipe, byte[]? image, RecipeSuggestion? idea = null)
{
    internal Recipe Recipe => recipe;
    internal RecipeSuggestion? Idea => idea;
    public string Name => recipe.Name;
    public string CopyDescription => $"Duplicate {Name}";
    internal double? Calories => portion.Calories;
    public string Meta => recipe.Info.Category.Length > 0 ? $"{recipe.Info.Category} · {recipe.Yield}" : recipe.Yield;
    public string Star => recipe.Info.Favorite ? "★" : "☆";
    public string StarDescription => recipe.Info.Favorite ? $"Remove {Name} from favorites" : $"Add {Name} to favorites";
    public bool HasPhoto => image is not null;
    public ImageSource? Photo => image is null ? null : AndroidFoodPhoto.Source(image);
    public bool Suggested => idea is not null;
    public string Reason => $"{idea?.Reason}  ›";
    private readonly Nutrition portion = recipe.ForPortion(recipe.BatchNutrition, 1, PortionUnit.Servings);
    public string Energy => $"{Nutrition.FormatCalories(portion.Calories)} per serving";
    public string Macros => $"P {Grams(portion.Protein)}   C {Grams(portion.Carbs)}   F {Grams(portion.Fat)}";
    public string Description => $"{Name}, {Meta}, {Energy}, protein {Grams(portion.Protein)}, carbs {Grams(portion.Carbs)}, fat {Grams(portion.Fat)}";
    private static string Grams(double? amount) => amount is double grams ? DiaryTargets.Format(grams, "g") : "—";
}

public partial class RecipeLibraryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private readonly ToolbarItem compactKitchen = new() { Text = "Kitchen", AutomationId = "CompactRecipeTools" };
    private int appearanceVersion;
    private bool opening;

    internal RecipeLibraryPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal, EntryDestination destination)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        InitializeComponent();
        tab = AllTab;
        suggestionMeal = meal ?? "Lunch";
        string action = destination == EntryDestination.Draft ? "Draft for" : "Logging for";
        LogDate.Text = meal is null ? $"{action} {day:D}" : $"{meal} · {day:D}";
        compactKitchen.Clicked += CompactKitchenClicked;
        Search.Completed += (_, _) => Search.Unfocus();
        SizeChanged += (_, _) => FitLibrary();
        Search.Focused += (_, _) => FitLibrary();
        Search.Unfocused += (_, _) => FitLibrary();
        SetKitchenLabels(null);
    }

    private void FitLibrary()
    {
        // A dismissed keyboard can leave the search box focused. Use available space
        // to restore the full library and keep the tools reachable in landscape.
        bool compact = Height is > 0 and < 425;
        KitchenTools.IsVisible = !compact;
        if (compact && !ToolbarItems.Contains(compactKitchen)) ToolbarItems.Add(compactKitchen);
        if (!compact && ToolbarItems.Contains(compactKitchen)) ToolbarItems.Remove(compactKitchen);
        LibraryHeading.IsVisible = CreateBar.IsVisible = !compact || !Search.IsFocused || Drafts.IsVisible;
    }

    private async void CompactKitchenClicked(object? sender, EventArgs args)
    {
        Search.Unfocus();
        switch (await DisplayActionSheetAsync("Kitchen", "Cancel", null, "Pantry", "Shopping list", "From pantry", "Meal ideas"))
        {
            case "Pantry": InventoryClicked(sender, args); break;
            case "Shopping list": ShoppingClicked(sender, args); break;
            case "From pantry": PantryClicked(sender, args); break;
            case "Meal ideas": IdeasClicked(sender, args); break;
        }
    }

    private void SetKitchenLabels(KitchenOverview? overview)
    {
        Stock.Text = overview?.StockLabel ?? "View stock";
        Groceries.Text = overview?.ShoppingLabel ?? "View list";
        SemanticProperties.SetDescription(InventoryButton, $"Pantry, {Stock.Text}");
        SemanticProperties.SetDescription(ShoppingButton, $"Shopping list, {MealPlanWeek.Containing(day).DateRange}, {Groceries.Text}");
    }

    private async Task RefreshKitchenAsync(int request)
    {
        KitchenOverview? overview = null;
        try { overview = await Task.Run(() => diary.ReadKitchenOverview(day, DailyNavigation.Today)); }
        catch (Exception error) when (error is SqliteException or InvalidDataException) { /* The shortcuts still work independently. */ }
        if (request == appearanceVersion) SetKitchenLabels(overview);
    }

    private int draftCount;
    private string suggestionMeal;
    private Button tab;
    private enum Ordering { Name, Recent, Energy, Servings }
    private Ordering sort;
    private Dictionary<string, DateOnly>? recent;
    private string? category;
    private RecipeCard[]? saved;
    private Dictionary<string, byte[]> thumbnails = [];
    private RecipeCard[]? suggestions;
    private int suggestionRequest;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        int request = ++appearanceVersion;
        _ = RefreshKitchenAsync(request);
        try
        {
            var (recipes, drafts, images) = await Task.Run(() => (diary.ReadRecipes(), diary.ReadRecipeDrafts(), diary.ReadRecipeThumbnails()));
            if (request != appearanceVersion)
                return;
            bool finished = saved is not null && recipes.Count > saved.Length;
            thumbnails = images;
            recent = sort == Ordering.Recent ? await Task.Run(() => diary.RecentRecipeDays(DailyNavigation.Today)) : null;
            if (request != appearanceVersion) return;
            saved = recipes.Select(r => new RecipeCard(r, images.GetValueOrDefault(r.Id))).ToArray();
            suggestions = null;
            if (finished)
            {
                sort = Ordering.Name;
                category = null;
                tab = AllTab;
                Search.Text = "";
            }
            if (!recipes.Any(r => r.Info.Category == category)) category = null;
            Drafts.ItemsSource = drafts;
            draftCount = drafts.Count;
            ShowDrafts(!finished && Drafts.IsVisible && draftCount > 0);
            if (tab == IdeasTab) await LoadSuggestionsAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == appearanceVersion)
            {
                saved = suggestions = null;
                Recipes.ItemsSource = null;
                Drafts.ItemsSource = null;
                DraftsButton.IsVisible = false;
                ShowStatus("Recipes could not load. Reopen the library to try again.");
            }
        }
    }

    protected override void OnDisappearing()
    {
        appearanceVersion++;
        suggestionRequest++;
        base.OnDisappearing();
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message;
        Status.IsVisible = message is not null;
    }

    private async void RecipeSelected(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: RecipeCard card })
        {
            string? selectedMeal = card.Suggested ? suggestionMeal : meal;
            await OpenAsync(() => new EntryPage(diary, day, meal: selectedMeal, destination: destination,
                recipe: card.Recipe, recipeCatalog: catalog));
        }
    }

    private void ShowDrafts(bool show)
    {
        LibraryTitle.Text = show ? "Import drafts" : saved?.Length is > 0 ? $"My recipes ({saved.Length})" : "My recipes";
        DraftsButton.IsVisible = draftCount > 0;
        DraftsButton.Text = show ? "Library" : $"Drafts ({draftCount})";
        Drafts.IsVisible = show;
        Recipes.IsVisible = Filters.IsVisible = !show;
        FitLibrary();
        ApplyFilters();
    }

    private void ResetClicked(object? sender, EventArgs e)
    {
        category = null;
        sort = Ordering.Name;
        tab = AllTab;
        Search.Text = "";
        Search.Unfocus();
        ApplyFilters();
    }

    private void SearchChanged(object? sender, TextChangedEventArgs e) => ApplyFilters();

    private void ApplyFilters()
    {
        if (saved is null) return;
        ResetFilters.IsVisible = !Drafts.IsVisible && (tab != AllTab || category != null ||
            sort != Ordering.Name || !string.IsNullOrWhiteSpace(Search.Text));
        if (Drafts.IsVisible)
        {
            ShowStatus("Unfinished imports · saved on this device");
            return;
        }
        foreach (var button in new[] { AllTab, StarredTab, ImportedTab, IdeasTab })
            FilterButtons.Select(button, tab == button);
        CategoryButton.Text = $"{category ?? "Category"} ▾";
        SuggestionMeal.IsVisible = tab == IdeasTab;
        SortButton.IsVisible = tab != IdeasTab;
        SortButton.Text = sort switch
        {
            Ordering.Recent => "Recent ▾", Ordering.Energy => "Kcal ▾", Ordering.Servings => "Yield ▾", _ => "Sort ▾"
        };
        SuggestionMeal.Text = $"1 serving · {suggestionMeal} ▾";
        var source = tab == IdeasTab ? suggestions : saved;
        var filtered = source?.Where(c => RecipeInfo.Matches(c.Recipe, Search.Text, category,
            tab == StarredTab, tab == ImportedTab)).ToArray();
        if (filtered != null && tab != IdeasTab)
        {
            filtered = sort switch
            {
                Ordering.Recent when recent != null => filtered.Where(c => recent.ContainsKey(c.Recipe.Id))
                    .OrderByDescending(c => recent[c.Recipe.Id]).ToArray(),
                Ordering.Energy => filtered.OrderBy(c => c.Calories ?? double.MaxValue).ToArray(),
                Ordering.Servings => filtered.OrderByDescending(c => c.Recipe.Servings).ToArray(),
                _ => filtered
            };
        }
        LibraryTitle.Text = filtered == null ? "My recipes" :
            ResetFilters.IsVisible ? $"{filtered.Length} of {saved.Length}" :
            saved.Length == 0 ? "My recipes" : $"My recipes ({saved.Length})";
        Recipes.ItemsSource = filtered;
        ShowStatus(filtered is null ? "Comparing pantry, targets and health checks…" :
            filtered.Length > 0 ? null : saved.Length == 0 ? "Import or create a recipe to get started." :
            sort == Ordering.Recent && tab != IdeasTab ? "No matching logged recipes. Choose Recent → Name to show all." :
            !string.IsNullOrWhiteSpace(Search.Text) || category != null ? "No matching recipes. Try a different search or category." :
            tab == StarredTab ? "Tap a star in All to save a favorite." : "No imported recipes yet.");
    }

    private async void SortClicked(object? sender, EventArgs e)
    {
        if (opening || saved == null) return;
        opening = true;
        try
        {
            string[] names = ["Name · A to Z", "Recently logged", "Calories per serving · lowest first", "Servings · highest first"];
            int index = Array.IndexOf(names, await DisplayActionSheetAsync("Sort recipes", "Cancel", null, names));
            if (index < 0) return;
            if ((Ordering)index == Ordering.Recent)
                recent = await Task.Run(() => diary.RecentRecipeDays(DailyNavigation.Today));
            sort = (Ordering)index;
            ApplyFilters();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("Couldn’t load recently logged recipes. Try again.");
        }
        finally { opening = false; }
    }

    private async void CopyClicked(object? sender, EventArgs e)
    {
        if (opening || sender is not Button { CommandParameter: RecipeCard card }) return;
        opening = true;
        try
        {
            string suggested = "Copy of " + card.Name;
            string? name = await DisplayPromptAsync("Duplicate recipe", "Name your new recipe. The original stays the same.",
                "Create copy", "Cancel", maxLength: Recipe.MaxNameLength,
                initialValue: suggested.Length <= Recipe.MaxNameLength ? suggested : "");
            if (name == null) return;
            if (string.IsNullOrWhiteSpace(name) || saved?.Any(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) == true)
            {
                await DisplayAlertAsync("Recipe name", "Choose a new, non-empty name.", "OK");
                return;
            }
            var copy = card.Recipe.AsVariation(name);
            await Task.Run(() => diary.SaveRecipe(copy, editing: false, source: card.Recipe));
            sort = Ordering.Name;
            await LoadAsync();
            Search.Text = copy.Name;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException or ArgumentException)
        {
            await DisplayAlertAsync("Duplicate recipe", "Couldn’t duplicate this recipe. Reopen the library to check the original.", "OK");
        }
        finally { opening = false; }
    }

    private async void CategoryClicked(object? sender, EventArgs e)
    {
        if (opening || saved is null) return;
        const string all = "All categories";
        var choice = await DisplayActionSheetAsync("Show recipes", "Cancel", null,
            [all, .. RecipeInfo.Choices(saved.Select(c => c.Recipe))]);
        if (choice is null or "Cancel") return;
        category = choice == all ? null : choice;
        ApplyFilters();
    }

    private async void StarClicked(object? sender, EventArgs e)
    {
        if (opening || sender is not Button { CommandParameter: RecipeCard card }) return;
        opening = true;
        try
        {
            var item = card.Recipe;
            bool favorite = !item.Info.Favorite;
            await Task.Run(() => diary.SetRecipeFavorite(item.Id, favorite));
            var updated = item with { Info = item.Info with { Favorite = favorite } };
            Update(saved);
            Update(suggestions);
            ApplyFilters();

            void Update(RecipeCard[]? cards)
            {
                if (cards is null) return;
                int index = Array.FindIndex(cards, c => c.Recipe.Id == item.Id);
                if (index >= 0)
                    cards[index] = new RecipeCard(updated, thumbnails.GetValueOrDefault(item.Id), cards[index].Idea);
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("Couldn’t change that favorite. Reopen the library and try again.");
        }
        finally { opening = false; }
    }

    private async void TabClicked(object? sender, EventArgs e)
    {
        if (opening || sender is not Button button) return;
        tab = button;
        ApplyFilters();
        if (tab == IdeasTab && suggestions is null) await LoadSuggestionsAsync();
    }

    private async void MealClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        string? choice = await DisplayActionSheetAsync("Compare one serving at", "Cancel", null,
            DiaryEntry.MealChoices(null, suggestionMeal));
        if (choice is null or "Cancel" || choice == suggestionMeal) return;
        suggestionMeal = choice;
        await LoadSuggestionsAsync();
    }

    private async Task LoadSuggestionsAsync()
    {
        int request = ++suggestionRequest;
        string selected = suggestionMeal;
        suggestions = null;
        ApplyFilters();
        try
        {
            var ranked = await Task.Run(() => diary.ReadRecipeSuggestions(DailyNavigation.Today, day, selected));
            if (request != suggestionRequest || saved is null) return;
            var byId = saved.ToDictionary(c => c.Recipe.Id);
            suggestions = ranked.Where(s => byId.ContainsKey(s.Recipe.Id))
                .Select(s => new RecipeCard(byId[s.Recipe.Id].Recipe, thumbnails.GetValueOrDefault(s.Recipe.Id), s)).ToArray();
            if (tab == IdeasTab) ApplyFilters();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == suggestionRequest && tab == IdeasTab)
                ShowStatus("Couldn’t compare recipes. Tap For you to retry.");
        }
    }

    private async void ReasonClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: RecipeCard { Idea: { } idea } })
            await DisplayAlertAsync(idea.Recipe.Name, idea.Explanation, "Close");
    }

    private void DraftsClicked(object? sender, EventArgs e) => ShowDrafts(!Drafts.IsVisible);

    private async void ResumeClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: RecipeImportDraft draft })
            await OpenAsync(() => draft.Edited is null ? new RecipeImportPage(diary, catalog, draft)
                : new RecipeEditorPage(diary, catalog, imported: draft));
    }

    private async void DeleteDraftClicked(object? sender, EventArgs e)
    {
        if (opening || sender is not Button { CommandParameter: RecipeImportDraft draft }) return;
        opening = true;
        try
        {
            if (!await DisplayAlertAsync("Delete recipe draft?", draft.Title, "Delete", "Cancel")) return;
            await Task.Run(() => diary.DeleteRecipeDraft(draft.Id));
            await LoadAsync();
        }
        catch (SqliteException) { ShowStatus("Couldn’t remove the draft. Try again."); }
        finally { opening = false; }
    }

    private async void NewRecipeClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new RecipeEditorPage(diary, catalog));

    private async void InventoryClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new PantryPage(diary, catalog, day));

    private async void ShoppingClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new ShoppingListPage(diary, catalog, day));

    private async void ImportClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new RecipeImportPage(diary, catalog));

    private async void LeftoversClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new LeftoversPage(diary, day, meal, destination));

    private async void IdeasClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new KitchenPage(diary, catalog, day, dates: false));

    private async void PantryClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new PantryRecipesPage(diary, catalog, day, meal, destination));

    private async Task OpenAsync(Func<ContentPage> page)
    {
        if (opening || !await PremiumAccess.RequireAsync(this, PremiumFeature.Recipes))
            return;
        opening = true;
        try { await Navigation.PushAsync(page()); }
        finally { opening = false; }
    }
}
