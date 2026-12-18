using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class FoodSearchPage
{
    private const string SourcePreference = "foods.source";
    private const string HistoryPreference = "foods.recentSearches";
    private Task<FoodDiscovery?>? discoveryTask;
    private string[] recentSearches = [];
    private string[] shortcuts = [];

    private int PreferredSource()
    {
        if (ingredientSelected != null) return 0;
        string id = Preferences.Default.Get(SourcePreference, "all");
        return Math.Max(0, Array.IndexOf(SourceIds, id));
    }

    // Load at most once per appearance, and only when searching by name.
    // A failed history read must never stop a plain catalog search.
    private async Task<FoodDiscovery?> LoadDiscoveryAsync()
    {
        var through = Day < DailyNavigation.Today ? Day : DailyNavigation.Today;
        var stars = favorites;
        var selectedMeal = ChosenMeal;
        try { return await Task.Run(() => diary.ReadFoodDiscovery(through, selectedMeal, stars)); }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException) { return null; }
    }

    private void RememberSearch()
    {
        if (scope != FoodScope.All || ingredientSelected != null) return;
        string stored = Preferences.Default.Get(HistoryPreference, "");
        string next = FoodSearchHistory.Remember(stored, Query);
        if (next == stored) return;
        Preferences.Default.Set(HistoryPreference, next);
        recentSearches = FoodSearchHistory.Read(next);
    }

    private void ClearSearchesClicked(object? sender, EventArgs e)
    {
        Preferences.Default.Remove(HistoryPreference);
        recentSearches = [];
        UpdateShortcuts([]);
    }

    private void UpdateShortcuts(IEnumerable<FoodSearchResult> results)
    {
        string query = Query;
        bool show = scope == FoodScope.All && ingredientSelected == null && !comparing;
        var discovery = discoveryTask is { IsCompletedSuccessfully: true } task ? task.Result : null;
        string[] terms = !show ? [] : FoodSearchHistory.Completions(query, recentSearches,
            results.Where(r => discovery?.IsMarked(r.LibraryKey) != true).Select(r => r.Name));
        bool history = query.Length == 0;
        ShortcutRow.IsVisible = terms.Length > 0;
        if (shortcuts.SequenceEqual(terms) && ClearSearches.IsVisible == history) return;
        ClearSearches.IsVisible = history;
        shortcuts = terms;
        SearchShortcuts.Clear();
        if (terms.Length == 0) return;

        if (history)
            SearchShortcuts.Add(new Label { Text = "Recent searches", Style = (Style)Application.Current!.Resources["Caption"],
                VerticalOptions = LayoutOptions.Center, FontSize = 13 });
        foreach (string term in terms)
        {
            var chip = new Button
            {
                Text = term, Style = (Style)Resources["FoodScope"], Padding = new Thickness(12, 0),
                CornerRadius = 20, MaximumWidthRequest = 230, LineBreakMode = LineBreakMode.TailTruncation
            };
            SemanticProperties.SetDescription(chip, $"Search for {term}");
            chip.Clicked += (_, _) => SearchBox.Text = term;
            SearchShortcuts.Add(chip);
        }
        _ = ShortcutScroll.ScrollToAsync(0, 0, false);
    }
}
