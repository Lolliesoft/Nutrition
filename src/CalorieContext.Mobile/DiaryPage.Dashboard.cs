using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private DashboardSettings display = new();
    private Task displayWrite = Task.CompletedTask;
    private bool displayReset;
    private DashboardShortcut[] visibleTools = [];
    private PlanReview? displayedReview;

    private void RememberExpansion()
    {
        if (display.RememberMeals)
            SaveDisplay(display with { ExpandedMeals = [..expandedMeals], MedicationsExpanded = medicationsExpanded });
    }

    // Serialize quick successive taps without blocking the next screen or writing an older state last.
    private void SaveDisplay(DashboardSettings settings)
    {
        display = settings;
        displayWrite = SaveAfterAsync(displayWrite);
        async Task SaveAfterAsync(Task previous)
        {
            await previous;
            try { await Task.Run(() => diary.SaveDashboardSettings(settings)); }
            catch (Exception error) when (error is SqliteException or InvalidDataException)
            {
                DiaryStatus.Text = "The Dashboard preference could not be saved.";
                DiaryStatus.IsVisible = true;
            }
        }
    }

    private void QuickToolsResized(object? sender, EventArgs e) => ArrangeTools();

    private void ArrangeTools()
    {
        if (QuickTools.Width <= 0) return;
        var visible = display.Visible(QuickTools.Width);
        if (MoreTools.IsVisible && visible.SequenceEqual(visibleTools)) return;
        visibleTools = visible;
        View[] tools = [WaterTool, NotesTool, CheckTool, BarcodeTool, FastTool, CopyTool];
        foreach (var tool in tools) tool.IsVisible = false;
        bool waterInRow = visible.Contains(DashboardShortcut.Water);
        var columns = new ColumnDefinitionCollection();
        for (int i = 0; i < visible.Length; i++)
        {
            var tool = tools[(int)visible[i]];
            columns.Add(new ColumnDefinition(waterInRow && tool != WaterTool ? new GridLength(44) : GridLength.Star));
            Grid.SetColumn(tool, i);
            tool.IsVisible = true;
        }
        columns.Add(new ColumnDefinition(waterInRow ? new GridLength(44) : GridLength.Star));
        QuickTools.ColumnDefinitions = columns;
        Grid.SetColumn(MoreTools, visible.Length);
        MoreTools.IsVisible = true;
    }

    private async void MoreToolsClicked(object? sender, EventArgs e)
    {
        if (opening || day != displayedDay) return;
        var hidden = display.Order.Except(visibleTools)
            .Where(tool => tool != DashboardShortcut.Water || !display.ShowWaterByCalories).ToArray();
        var choice = await DisplayActionSheetAsync("Diary shortcuts", "Cancel", null,
            [..hidden.Select(DashboardSettings.Label), "Daily nutrition", "Manage foods", "Copy yesterday’s meal", "Arrange shortcuts"]);
        if (choice == "Manage foods") { await ManageFoodsAsync(null); return; }
        if (choice == "Daily nutrition") { DailyNutritionClicked(sender, e); return; }
        if (choice == "Copy yesterday’s meal") await CopyYesterdayAsync(null);
        else if (choice == "Arrange shortcuts")
        {
            displayReset = true;
            await OpenDiaryPageAsync(() => new DashboardSettingsPage(diary, display));
        }
        else
        {
            foreach (var item in hidden.Where(item => DashboardSettings.Label(item) == choice))
                switch (item)
                {
                    case DashboardShortcut.Water: WaterClicked(sender, e); break;
                    case DashboardShortcut.Notes: NotesClicked(sender, e); break;
                    case DashboardShortcut.CheckIn: CheckInClicked(sender, e); break;
                    case DashboardShortcut.Barcode: BarcodeClicked(sender, e); break;
                    case DashboardShortcut.Fasting: FastingClicked(sender, e); break;
                    case DashboardShortcut.CopyDay: CopyDayClicked(sender, e); break;
                }
        }
    }

    private async void DailyNutritionClicked(object? sender, EventArgs e) =>
        await OpenDiaryPageAsync(() => new NutritionHistoryPage(diary, day, daily: true));

    private void ReviewChanged(object? sender, PlanReview? review)
    {
        displayedReview = review;
        AdvisorStrip.IsVisible = review?.Alerts.Count > 0;
        AlertSummary.Text = AdvisorStrip.IsVisible ? review!.Heading + "  ›" : null;
    }

    private async void AdvisorReviewClicked(object? sender, EventArgs e)
    {
        if (opening || displayedReview is not { } review || displayedDay != day) return;
        opening = true;
        try
        {
            if (await DisplayAlertAsync(Progress.Projected ? "Projected · Health Advisor" : "Consumed · Health Advisor",
                string.Join("\n\n", review.Alerts), "Review settings", "Close"))
            {
                var settings = await Task.Run(diary.ReadHealthAdvisorSettings);
                if (Navigation.NavigationStack.LastOrDefault() == this)
                    await Navigation.PushAsync(new HealthAdvisorPage(diary, settings));
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Health Advisor", "Could not open your settings.", "OK");
        }
        finally { opening = false; }
    }

    private async void CopyYesterdayClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string meal }) await CopyYesterdayAsync(meal);
    }

    private async Task CopyYesterdayAsync(string? meal)
    {
        if (opening || day != displayedDay) return;
        var target = day;
        opening = true;
        try
        {
            var previous = target == DateOnly.MinValue ? Array.Empty<DiaryEntry>() :
                await Task.Run(() => diary.ReadDay(target.AddDays(-1)));
            if (previous.Count == 0)
            {
                await DisplayAlertAsync("Copy meal", "No foods were logged on the preceding date.", "OK");
                return;
            }
            var meals = previous.GroupBy(f => f.Meal).ToDictionary(g => g.Key, g => g.ToArray());
            if (meal is null)
            {
                var options = DiaryEntry.MealChoices(previous).Where(meals.ContainsKey).ToArray();
                var labels = options.Select(name => $"{name} · {DiaryMeal.PlanEnergy(meals[name])}").ToArray();
                int index = Array.IndexOf(labels, await DisplayActionSheetAsync($"Copy from {target.AddDays(-1):MMM d}", "Cancel", null, labels));
                if (index < 0) return;
                meal = options[index];
            }
            if (!meals.TryGetValue(meal, out var foods)) return;
            var portions = string.Join("\n", foods.Select(f => f.Name + (f.HasPortion ? $" · {f.PortionDescription}" : "")));
            if (!await DisplayAlertAsync($"Copy {meal}?", $"{target.AddDays(-1):D} → {target:D}\n\n{portions}\n\nAdd to logged foods and keep existing entries.",
                "Copy meal", "Cancel") || day != target || Navigation.NavigationStack.LastOrDefault() != this) return;
            if (await Task.Run(() => diary.CopyYesterdayMeal(target, meal, foods)))
            {
                expandedMeals.Add(meal);
                RememberExpansion();
            }
            else await DisplayAlertAsync("Meal changed", "Review the preceding day and try again.", "OK");
            await RefreshSelectedDayAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Copy meal", "The meal could not be copied. Check the diary and try again.", "OK");
        }
        finally { opening = false; }
    }

    private async Task EditLoggedFoodAsync(DiaryEntry entry)
    {
        CatalogFood? food = entry.FoodId is int id ? await catalog.GetAsync(id) : null;
        if (entry.Day == day && Navigation.NavigationStack.LastOrDefault() == this)
            await Navigation.PushAsync(new EntryPage(diary, entry.Day, food, entry, recipeCatalog: catalog));
    }

    private async void LoggedFoodHeld(object? sender, EventArgs e)
    {
        if (opening || day != displayedDay || sender is not LoggedFoodRow { BindingContext: DiaryEntry entry } || entry.Day != day) return;
        opening = true;
        try
        {
            var favorite = FoodFavorite.ForEntry(entry);
            bool? starred = favorite is { } key ? await Task.Run(() => diary.ReadFavoriteState(key)) : null;
            string favoriteAction = starred switch { true => "Remove from Favorites", false => "Add to Favorites", null => "Save as favorite food" };
            if (entry.Day != day || Navigation.NavigationStack.LastOrDefault() != this) return;
            string? choice = await DisplayActionSheetAsync(entry.Name, "Cancel", "Delete", "Edit", "Find alternatives", "Duplicate", "Move", favoriteAction);
            if (entry.Day != day) return;
            if (choice == "Edit") { await EditLoggedFoodAsync(entry); return; }
            if (choice == "Find alternatives")
            {
                await Navigation.PushAsync(new FoodSwapPage(diary, catalog, new(entry, EntryDestination.Diary)));
                return;
            }
            if (choice == favoriteAction)
            {
                if (starred.HasValue && favorite is { } item)
                    await Task.Run(() => diary.SetFoodFavorite(item, !starred.Value));
                else if (await DisplayAlertAsync("Save to Favorites?", "Save this portion as a custom food and mark it as a favorite?", "Save", "Cancel"))
                    await Task.Run(() => diary.FavoritePortion(entry));
                return;
            }
            string? meal = null;
            LoggedFoodAction action;
            switch (choice)
            {
                case "Duplicate":
                    if (!await DisplayAlertAsync("Duplicate entry?", $"Add another {entry.Name} to {entry.Meal} on {entry.Day:D}?", "Duplicate", "Cancel")) return;
                    action = LoggedFoodAction.Duplicate;
                    break;
                case "Move":
                    if (Meals.ItemsSource is not DiaryMealGroup[] groups) return;
                    var names = DiaryEntry.Meals.Concat(groups.Select(group => group.Name))
                        .Distinct().Where(name => name != entry.Meal).ToArray();
                    meal = await DisplayActionSheetAsync("Move to meal", "Cancel", null, names);
                    if (!names.Contains(meal)) return;
                    action = LoggedFoodAction.Move;
                    break;
                case "Delete":
                    if (!await DisplayAlertAsync("Delete this entry?", $"{entry.Meal} · {entry.Name}\n{entry.Day:D}", "Delete", "Cancel")) return;
                    action = LoggedFoodAction.Delete;
                    break;
                default: return;
            }
            if (day != entry.Day || Navigation.NavigationStack.LastOrDefault() != this) return;
            if (!await Task.Run(() => diary.ChangeLoggedFood(entry, action, meal)))
                await DisplayAlertAsync("Entry changed", "Review the updated diary before trying again.", "OK");
            else if (meal is not null)
            {
                expandedMeals.Add(meal);
                RememberExpansion();
            }
            await RefreshSelectedDayAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException or InvalidOperationException)
        {
            await DisplayAlertAsync("Diary", "Could not apply the change. Reopen the diary and try again.", "OK");
        }
        finally { opening = false; }
    }
}
