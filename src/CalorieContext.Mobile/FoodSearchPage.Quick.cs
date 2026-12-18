using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class FoodSearchPage
{
    private const string QuickMealPreference = "foods.quickMeal";
    private string quickMeal;
    private bool CanLogHere => ingredientSelected == null && destination == EntryDestination.Diary;
    private string? ChosenMeal => CanLogHere && quickMeal.Length > 0 ? quickMeal : meal;
    private FoodPreferences foodPreferences = new();
    private bool organizing, pinnedOnly;
    private string? collection;
    private QuickLogReceipt? receipt;

    private void RefreshFoodTools()
    {
        FavoriteTools.IsVisible = CanLogHere && scope == FoodScope.Favorites && !comparing;
        CollectionFilter.Text = (pinnedOnly ? "Pinned" : collection ?? "All favorites") + " ▾";
        OrganizeButton.Text = organizing ? "Done" : "Organize";
        QuickReceipt.IsVisible = receipt?.Day == Day && !comparing && !organizing;
        FoodActions.IsVisible = ingredientSelected == null && !comparing && !QuickReceipt.IsVisible;
    }

    private void SetQuickPortion(FoodSearchResult row)
    {
        var pref = foodPreferences.For(row.FavoriteKey);
        row.QuickPortion = null;
        row.DisplayName = row.Name;
        row.DisplaySource = (scope == FoodScope.Favorites && pref.Pinned ? "Pinned  ·  " : "") + row.Source;
        if (organizing && !comparing)
        {
            row.DisplayName += "\n" + (pref.Collections.Length == 0 ? "Tap to organize" : string.Join(" · ", pref.Collections));
            return;
        }
        if (!CanLogHere || comparing || row.AsIngredient() is not { IsValid: true } basis) return;
        var recent = row.FavoriteKey is { } key ? recentFoods.FirstOrDefault(e => FoodFavorite.ForEntry(e) == key) : null;
        var chosen = FoodPreferences.Preferred(basis, pref.Portion, recent);
        row.QuickPortion = chosen;
        string label = pref.Portion?.Apply(basis) != null ? pref.Portion.Label + " · " : "";
        row.PortionText = label + chosen.Portion + " ▾";
    }

    private async Task<bool> ChooseMealAsync()
    {
        var choice = await DisplayActionSheetAsync($"Log on {Day:MMM d}", "Cancel", null, DiaryEntry.Meals.ToArray());
        if (!DiaryEntry.Meals.Contains(choice)) return false;
        quickMeal = choice;
        discoveryTask = null;
        Preferences.Default.Set(QuickMealPreference, choice);
        ShowLoggingContext();
        return true;
    }

    private async void QuickMealClicked(object? sender, EventArgs args)
    {
        if (opening) return;
        opening = true;
        try
        {
            if (!await ChooseMealAsync()) return;
            if (personalized && scope == FoodScope.Recent)
                RecentOrderClicked(ForYou, EventArgs.Empty);
            else if (scope == FoodScope.All) await RefreshResultsAsync();
        }
        finally { opening = false; }
    }

    private async void HistoryClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new MealHistoryPage(diary, Day, ChosenMeal, ShowReceipt));

    private async void QuickLogClicked(object? sender, EventArgs args)
    {
        if (opening || comparing || organizing || !CanLogHere ||
            sender is not Button { CommandParameter: FoodSearchResult { QuickPortion: { } food } }) return;
        opening = true;
        try
        {
            if (SearchBox.Handler != null) await SearchBox.HideSoftInputAsync(CancellationToken.None);
            SearchBox.Unfocus();
            if (quickMeal.Length == 0 && !await ChooseMealAsync()) return;
            RememberSearch();
            var entry = new ScanPortion(food).Entry(Day, quickMeal);
            var result = await ReviewAndLogAsync(this, diary, [entry]);
            if (result != null)
            {
                ShowReceipt(result.Value.Review, result.Value.Receipt);
                discoveryTask = null;
                await ReloadRecentAsync();
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Food not added", "Check this portion in Food details and try again.", "OK"); }
        finally { opening = false; }
    }

    internal static async Task<(ScanReview Review, QuickLogReceipt Receipt)?> ReviewAndLogAsync(
        Page page, DiaryStore store, DiaryEntry[] foods, DiaryEntry[]? originals = null)
    {
        var review = await Task.Run(() => store.ReviewScans(foods, EntryDestination.Diary));
        bool duplicate = foods.Any(e => review.Existing.Any(a => a.Meal == e.Meal && a.Name == e.Name));
        if (duplicate || review.Checks.Alerts.Count > 0 || originals != null)
        {
            string description = foods.Length == 1 ? foods[0].Name : $"{foods.Length} foods";
            string message = $"{review.Meal} · {review.Day:MMM d, yyyy}\n{description} · {Nutrition.FormatCalories(review.Total.Calories)}";
            if (duplicate) message += "\nA food with the same name is already in this meal.";
            if (review.Checks.Alerts.Count != 0) message += "\n\nHealth Advisor\n" + string.Join("\n", review.Checks.Alerts);
            if (!await page.DisplayAlertAsync("Add to diary?", message, "Add", "Cancel")) return null;
        }
        var saved = await Task.Run(() => store.LogReviewedFoods(review, originals));
        if (saved != null) return (review, saved);
        await page.DisplayAlertAsync("Diary changed", "Review the meal again. Nothing was added.", "OK");
        return null;
    }

    private void ShowReceipt(ScanReview review, QuickLogReceipt added)
    {
        receipt = added;
        UpdateMealTotal([..review.Existing, ..added.Added], added.Meal);
        RefreshFoodTools();
    }

    private void UpdateMealTotal(IEnumerable<DiaryEntry> rows, string target)
    {
        var total = Nutrition.Total(rows.Where(e => e.Meal == target).ToArray());
        QuickSummary.Text = $"{target} · {Nutrition.FormatCalories(total.Calories)}";
        QuickMacros.Text = $"Protein {Nutrition.FormatGrams(total.Protein)} · Carbs {Nutrition.FormatGrams(total.Carbs)} · Fat {Nutrition.FormatGrams(total.Fat)}";
    }

    // A read error after a successful commit must never prompt a duplicate save.
    private async Task ReloadRecentAsync()
    {
        try
        {
            recentFoods = await Task.Run(diary.ReadRecentFoods);
            recentUnavailable = false;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            recentFoods = [];
            recentUnavailable = true;
        }
    }

    private void DoneQuickClicked(object? sender, EventArgs e)
    {
        receipt = null;
        RefreshFoodTools();
    }

    private async void UndoQuickClicked(object? sender, EventArgs e)
    {
        if (opening || receipt is not { } last) return;
        opening = true;
        try
        {
            if (!await Task.Run(() => diary.UndoQuickLog(last)))
                await DisplayAlertAsync("Entry changed", "Open the diary to review it. Nothing was removed.", "OK");
            DoneQuickClicked(sender, e);
            discoveryTask = null;
            await ReloadRecentAsync();
            await RefreshResultsAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not undo", "Check the diary before trying again.", "OK"); }
        finally { opening = false; }
    }

    private async void ChoosePortionClicked(object? sender, EventArgs e)
    {
        if (opening || sender is not Button { CommandParameter: FoodSearchResult { FavoriteKey: { } key, QuickPortion: { } basis } row }) return;
        opening = true;
        try
        {
            var current = foodPreferences.For(key).Portion;
            var choices = new List<string>();
            if (basis.Serving == null || basis.Measurements.Weight.HasValue) choices.Add("Grams");
            if (basis.Serving != null) choices.Add("Servings");
            if (current != null) choices.Add("Use last logged portion");
            var answer = await DisplayActionSheetAsync("My usual portion", "Cancel", null, choices.ToArray());
            if (answer == "Use last logged portion") { await SavePreferenceAsync(key, p => p with { Portion = null }); return; }
            if (answer is not ("Grams" or "Servings")) return;
            var unit = answer == "Grams" ? PortionUnit.Grams : PortionUnit.Servings;
            var initial = basis.Measurements.Convert(basis.Amount, basis.Unit, unit);
            var amount = await DisplayPromptAsync(answer, unit == PortionUnit.Grams ? row.Name : basis.Serving!,
                "Next", "Cancel", keyboard: Keyboard.Numeric, initialValue: initial?.ToString("0.####") ?? "");
            if (amount == null) return;
            if (!Nutrition.TryParseAmount(amount, out double number) || basis.ForPortion(number, unit) is not { } portion)
            {
                await DisplayAlertAsync("Check amount", "Enter a positive portion.", "OK");
                return;
            }
            var label = await DisplayPromptAsync("Name this portion", $"{portion.Portion} · {portion.Energy}\nUse it for future logs of this food.",
                "Save", "Cancel", "e.g. 2 eggs, my cup, one slice", 48, initialValue: current?.Label ?? "");
            if (label == null) return;
            var saved = new PersonalPortion(string.IsNullOrWhiteSpace(label) ? "Usual" : label.Trim(), basis.Serving, number, unit);
            await SavePreferenceAsync(key, p => p with { Portion = saved });
        }
        finally { opening = false; }
    }

    private bool InCollection(FoodFavorite? id)
    {
        var prefs = foodPreferences.For(id);
        return pinnedOnly ? prefs.Pinned : collection == null || prefs.Collections.Contains(collection, StringComparer.OrdinalIgnoreCase);
    }

    private async void FilterCollectionClicked(object? sender, EventArgs args)
    {
        string[] groups = foodPreferences.Groups(favorites).Select(n => "Collection · " + n).ToArray();
        string? choice = await DisplayActionSheetAsync("Show favorites", "Cancel", null, ["All favorites", "Pinned", ..groups]);
        if (choice is null or "Cancel") return;
        pinnedOnly = choice == "Pinned";
        collection = groups.Contains(choice) ? choice["Collection · ".Length..] : null;
        await RefreshResultsAsync();
    }

    private async void OrganizeClicked(object? sender, EventArgs args)
    {
        organizing = !organizing;
        await RefreshResultsAsync();
    }

    private async Task OrganizeFoodAsync(FoodFavorite key, string name)
    {
        if (opening) return;
        opening = true;
        try
        {
            var current = foodPreferences.For(key);
            string pin = current.Pinned ? "Unpin" : "Pin to top";
            var groups = foodPreferences.Groups(favorites).ToArray();
            string[] labels = groups.Select(n => (current.Collections.Contains(n, StringComparer.OrdinalIgnoreCase)
                ? "Remove from " : "Add to ") + n).ToArray();
            string? choice = await DisplayActionSheetAsync(name, "Cancel", null, [pin, "New collection", ..labels]);
            if (choice == pin) await SavePreferenceAsync(key, p => p with { Pinned = !current.Pinned });
            else if (choice == "New collection")
            {
                string? group = (await DisplayPromptAsync("New collection", "Group favorites by meal, activity or occasion.", "Add", "Cancel", maxLength: 36))?.Trim();
                if (!string.IsNullOrEmpty(group) && !current.Collections.Contains(group, StringComparer.OrdinalIgnoreCase))
                    await SavePreferenceAsync(key, p => p.Toggle(group));
            }
            else
            {
                int i = Array.IndexOf(labels, choice);
                if (i >= 0) await SavePreferenceAsync(key, p => p.Toggle(groups[i]));
            }
        }
        finally { opening = false; }
    }

    private async Task SavePreferenceAsync(FoodFavorite key, Func<FoodPreference, FoodPreference> change)
    {
        try
        {
            foodPreferences = await Task.Run(() => diary.ChangeFoodPreference(key, change));
            await RefreshResultsAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not save preference", "Check the serving name and portion. Each food supports up to 30 collections.", "OK"); }
    }
}
