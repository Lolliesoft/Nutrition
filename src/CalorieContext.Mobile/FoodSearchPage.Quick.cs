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
        EditQuick.IsVisible = receipt?.Added.Length == 1;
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
        var recent = row.FavoriteKey is { } key ? recentByKey.GetValueOrDefault(key) : null;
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
            sender is not Button { CommandParameter: FoodSearchResult { QuickPortion: { } food } row }) return;
        opening = true;
        var targetDay = Day;
        try
        {
            if (SearchBox.Handler != null) await SearchBox.HideSoftInputAsync(CancellationToken.None);
            SearchBox.Unfocus();
            if (quickMeal.Length == 0 && !await ChooseMealAsync()) return;
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (targetDay != Day)
            {
                ShowLoggingContext();
                await DisplayAlertAsync("Date changed", "Check the date and tap + again. Nothing was added.", "OK");
                return;
            }
            RememberSearch();
            var entry = new ScanPortion(food).Entry(targetDay, quickMeal);
            var result = await ReviewAndLogAsync(this, diary, [entry]);
            if (result != null)
            {
                ShowReceipt(result.Value.Review, result.Value.Receipt);
                discoveryTask = null;
                await ReloadRecentAsync();
                RestorePreview(row);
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
        if (page.Navigation.NavigationStack.LastOrDefault() != page) return null;
        bool duplicate = DiaryStore.HasDuplicate(foods, review.Existing);
        if (duplicate || review.Checks.Alerts.Count > 0 || originals != null)
        {
            string description = foods.Length == 1 ? foods[0].Name : $"{foods.Length} foods";
            string message = $"{review.Meal} · {review.Day:MMM d, yyyy}\n{description} · {Nutrition.FormatCalories(review.Total.Calories)}";
            if (duplicate) message += "\nA matching food is already in this meal. This will add another portion.";
            if (review.Checks.Alerts.Count != 0) message += "\n\nHealth Advisor\n" + string.Join("\n", review.Checks.Alerts);
            if (!await page.DisplayAlertAsync("Add to diary?", message, "Add", "Cancel")) return null;
        }
        if (page.Navigation.NavigationStack.LastOrDefault() != page ||
            !await PremiumAccess.RequireAsync(page, PremiumFeature.Diary)) return null;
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
            SetRecentFoods(await Task.Run(diary.ReadRecentFoods));
            recentUnavailable = false;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            SetRecentFoods([]);
            recentUnavailable = true;
        }
    }

    private void DoneQuickClicked(object? sender, EventArgs e)
    {
        receipt = null;
        RefreshFoodTools();
    }

    private async void EditQuickClicked(object? sender, EventArgs e)
    {
        if (opening || receipt is not { Added: [var entry] } last || last.Day != Day) return;
        opening = true;
        try
        {
            var current = await Task.Run(() => diary.CanEditQuickLog(last));
            if (receipt != last || last.Day != Day || Navigation.NavigationStack.LastOrDefault() != this) return;
            if (!current)
            {
                DoneQuickClicked(sender, e);
                await DisplayAlertAsync("Entry changed", "Open the diary to review the current portion.", "OK");
                return;
            }
            if (await PremiumAccess.RequireAsync(this, PremiumFeature.Diary))
                await Navigation.PushAsync(new EntryPage(diary, last.Day, original: entry, recipeCatalog: catalog));
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Cannot open entry", "Try again from the diary. The food is already logged.", "OK"); }
        finally { opening = false; }
    }

    private void RestorePreview(FoodSearchResult row)
    {
        if (row.AsIngredient() is not { IsValid: true } basis) return;
        if (row.FavoriteKey is not { } key) { row.PreviewOnce(basis); return; }
        var saved = foodPreferences.For(key).Portion;
        var chosen = FoodPreferences.Preferred(basis, saved, recentByKey.GetValueOrDefault(key));
        row.PreviewOnce(chosen, saved?.Apply(basis) != null ? saved.Label + " · " : "");
    }

    private async void UndoQuickClicked(object? sender, EventArgs e)
    {
        if (opening || receipt is not { } last) return;
        opening = true;
        try
        {
            if (last.Day != Day)
            {
                ShowLoggingContext();
                await DisplayAlertAsync("Date changed", $"Open the diary for {last.Day:D} to review the food. Nothing was removed.", "OK");
                return;
            }
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Diary)) return;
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
        if (opening || sender is not Button { CommandParameter: FoodSearchResult { QuickPortion: { } basis } row }) return;
        opening = true;
        try
        {
            var pref = foodPreferences.For(row.FavoriteKey);
            var library = pref.Library.ToArray();
            PersonalPortion? edit = null;
            var once = new Dictionary<string, RecipeIngredient>();
            foreach (var (name, factor) in new[] { ("Half", .5), ("Double", 2d) })
                if (FoodPreferences.ScaleOnce(basis, factor) is { } portionOption)
                    once[$"{name} once · {portionOption.Portion} · {portionOption.Energy}"] = portionOption;
            if (row.AsIngredient() is { IsValid: true } original)
            {
                const string exact = "Enter amount once", reset = "Reset preview";
                var normal = row.FavoriteKey is { } id
                    ? FoodPreferences.Preferred(original, pref.Portion, recentByKey.GetValueOrDefault(id)) : original;
                var options = new List<string> { exact };
                options.AddRange(once.Keys);
                if (normal.Amount != basis.Amount || normal.Unit != basis.Unit) options.Add(reset);
                string manage = library.Length == 0 ? "Save a default portion" : "My default portions";
                if (row.FavoriteKey != null) options.Add(manage);
                string? pick = await DisplayActionSheetAsync($"{basis.Portion} · {basis.Energy}", "Cancel", null, options.ToArray());
                if (pick == exact)
                {
                    var title = basis.UsesGrams ? "Grams" : "Servings";
                    string input = basis.Amount.ToString(System.Globalization.CultureInfo.CurrentCulture);
                    while (await DisplayPromptAsync(title, $"{row.Name}\nPreview this amount without changing your default.",
                        "Preview", "Cancel", keyboard: Keyboard.Numeric, initialValue: input) is { } typed)
                    {
                        if (FoodPreferences.AmountOnce(basis, typed) is { } exactPortion)
                        {
                            row.PreviewOnce(exactPortion);
                            break;
                        }
                        input = typed;
                        await DisplayAlertAsync("Check amount", "Enter a positive portion.", "OK");
                    }
                    return;
                }
                if (pick == reset) { RestorePreview(row); return; }
                if (pick != manage)
                {
                    if (pick != null && once.TryGetValue(pick, out var preview)) row.PreviewOnce(preview);
                    return;
                }
            }
            if (row.FavoriteKey is not { } key) return;
            if (library.Length > 0)
            {
                var titles = library.Select((p, i) => $"{i + 1}. {p.Label} · {p.Apply(basis)?.Portion ?? "Check label"}" +
                    (p == pref.Portion ? "  ✓" : "")).ToArray();
                var actions = new List<string>(titles);
                if (library.Length < FoodPreference.PortionLimit) actions.Add("New portion");
                if (pref.Portion != null) actions.Add("Use last logged portion");
                actions.Add("Edit or remove");
                var pick = await DisplayActionSheetAsync("Choose a default portion", "Cancel", null, actions.ToArray());
                if (pick == "Use last logged portion") { await SavePreferenceAsync(key, p => p.UseRecent()); return; }
                if (pick == "Edit or remove")
                {
                    int index = Array.IndexOf(titles, await DisplayActionSheetAsync("My portions", "Cancel", null, titles));
                    if (index < 0) return;
                    edit = library[index];
                    var action = await DisplayActionSheetAsync(edit.Label, "Cancel", "Remove", "Edit");
                    if (action == "Remove")
                    {
                        if (await DisplayAlertAsync("Remove portion?", $"Remove {edit.Label} from this food? Logged meals stay unchanged.", "Remove", "Cancel"))
                            await SavePreferenceAsync(key, p => p.Remove(edit));
                        return;
                    }
                    if (action != "Edit") return;
                }
                else if (pick != "New portion")
                {
                    int index = Array.IndexOf(titles, pick);
                    if (index < 0) return;
                    if (library[index].Apply(basis) == null)
                        await DisplayAlertAsync("Serving changed", "Edit this portion against the current label before using it.", "OK");
                    else await SavePreferenceAsync(key, p => p.Use(library[index]));
                    return;
                }
            }
            var choices = new List<string>();
            if (basis.Serving == null || basis.Measurements.Weight.HasValue) choices.Add("Grams");
            if (basis.Serving != null) choices.Add("Servings");
            var answer = choices.Count == 1 ? choices[0] : await DisplayActionSheetAsync("Measure by", "Cancel", null, choices.ToArray());
            if (answer is not ("Grams" or "Servings")) return;
            var unit = answer == "Grams" ? PortionUnit.Grams : PortionUnit.Servings;
            var starting = edit?.Apply(basis) ?? basis;
            var initial = starting.Measurements.Convert(starting.Amount, starting.Unit, unit);
            var amount = await DisplayPromptAsync(answer, unit == PortionUnit.Grams ? row.Name : basis.Serving!,
                "Next", "Cancel", keyboard: Keyboard.Numeric, initialValue: initial?.ToString("0.####") ?? "");
            if (amount == null) return;
            if (!Nutrition.TryParseAmount(amount, out double number) || basis.ForPortion(number, unit) is not { } portion)
            {
                await DisplayAlertAsync("Check amount", "Enter a positive portion.", "OK");
                return;
            }
            var label = await DisplayPromptAsync("Name this portion", $"{portion.Portion} · {portion.Energy}\nUse it for future logs of this food.",
                "Save", "Cancel", "e.g. 2 eggs, my cup, one slice", 48, initialValue: edit?.Label ?? "");
            if (label == null) return;
            var saved = new PersonalPortion(string.IsNullOrWhiteSpace(label) ? "Usual" : label.Trim(), basis.Serving, number, unit);
            if (library.Any(p => p != edit && string.Equals(p.Label, saved.Label, StringComparison.OrdinalIgnoreCase)))
            {
                await DisplayAlertAsync("Name already used", "Choose another name or edit the saved portion.", "OK");
                return;
            }
            await SavePreferenceAsync(key, p => (edit == null ? p : p.Remove(edit)).Use(saved));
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
