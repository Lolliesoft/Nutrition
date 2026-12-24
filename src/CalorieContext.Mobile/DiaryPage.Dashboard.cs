using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private DashboardSettings display = new();
    private Task displayWrite = Task.CompletedTask;
    private bool displayReset;
    private DashboardShortcut[] visibleTools = [];
    private PlanReview? displayedReview;

    private async void NextMealClicked(object? sender, EventArgs e)
    {
        if (NextMealPanel.BindingContext is DiaryMeal next && next.Draft.FirstOrDefault()?.Day == day)
            await EditPlannedAsync(next.Draft);
    }

    // Optional weekly work stays off the first diary render. Ignore stale date changes.
    private async Task ShowKitchenAsync(DateOnly selected, DateOnly today, int request)
    {
        if (!PremiumAccess.Allows(PremiumFeature.Pantry)) return;
        try
        {
            var data = await Task.Run(() => diary.ReadKitchenOverview(selected, today));
            if (request != refreshVersion || day != selected || !PremiumAccess.Allows(PremiumFeature.Pantry)) return;
            KitchenPeriod.Text = $"Kitchen · {data.Week.DateRange}";
            KitchenDates.Text = $"Stock today · {data.Low} low · {data.Dates} past date or due within 7 days";
            KitchenPantry.Text = data.Pantry.Count == 1 ? "Pantry · 1 batch" : $"Pantry · {data.Pantry.Count} batches";
            KitchenBuy.Text = data.PlanChanged ? $"Review · {data.ToBuy} to buy" : $"Shopping · {data.ToBuy} to buy";
            KitchenPanel.IsVisible = true;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            if (request != refreshVersion) return;
            KitchenPeriod.Text = "Kitchen";
            KitchenDates.Text = "Counts unavailable. Open the list to review.";
            KitchenPantry.Text = "Pantry";
            KitchenBuy.Text = "Shopping list";
            KitchenPanel.IsVisible = true;
        }
    }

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
        var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
        var visible = display.Visible(QuickTools.Width, scale);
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

    private void ArrangeSections()
    {
        View[] sections = [NutritionSection, ActivitySection, AdvisorStrip, FastingTimer];
        for (int i = 0; i < display.Sections.Length; i++)
        {
            var item = sections[(int)display.Sections[i]];
            Grid.SetRow(item, i);
            item.Margin = new Thickness(0, i == 0 ? 0 : 6, 0, 0);
        }
        ShowLinks();
    }

    private DashboardLink[] renderedLinks = [];
    private readonly List<(GlyphView Icon, Label Caption)> linkLabels = [];
    private Button? workoutButton;
    private Border? workoutBadge;
    private Label? workoutCount;

    private void ShowLinks()
    {
        // Build only the selected shortcuts. A normal diary refresh reuses the same controls.
        bool show = display.LinkStyle != DashboardLinkStyle.MoreOnly;
        LinkBar.IsVisible = show;
        if (!show) return;
        if (!renderedLinks.SequenceEqual(display.Links))
        {
            LinkBar.Children.Clear();
            linkLabels.Clear();
            workoutButton = null;
            workoutCount = null;
            workoutBadge = null;
            renderedLinks = [..display.Links];
            for (int i = 0; i < renderedLinks.Length; i++)
                LinkBar.Add(CreateShortcut(renderedLinks[i]), i);
        }
        LinkBarResized(this, EventArgs.Empty);
    }

    private Grid CreateShortcut(DashboardLink link)
    {
        var (symbol, text) = link switch
        {
            DashboardLink.Recipes => (AppGlyph.Recipes, "Recipes"),
            DashboardLink.MealPlan => (AppGlyph.Streak, "Meal plan"),
            DashboardLink.Workouts => (AppGlyph.Workout, "Workouts"),
            DashboardLink.Shopping => (AppGlyph.Basket, "Shopping"),
            DashboardLink.Goals => (AppGlyph.Target, "Goals"),
            DashboardLink.Recap => (AppGlyph.Trends, "Recap"),
            DashboardLink.Kitchen => (AppGlyph.Food, "Kitchen"),
            DashboardLink.Pantry => (AppGlyph.Pantry, "Pantry"),
            DashboardLink.NewRecipe => (AppGlyph.Plus, "New recipe"),
            _ => throw new ArgumentOutOfRangeException(nameof(link))
        };
        var button = new Button { AutomationId = "Dashboard" + link, Style = (Style)Resources["DashboardShortcut"] };
        SemanticProperties.SetDescription(button, DashboardSettings.Label(link));
        button.Clicked += async (_, _) => await OpenLinkAsync(link);
        var icon = new GlyphView { Symbol = symbol, Style = (Style)Resources["DashboardShortcutGlyph"] };
        var caption = new Label { Text = text, FontSize = 13, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        caption.SetDynamicResource(Label.TextColorProperty, "Accent");
        linkLabels.Add((icon, caption));
        var cell = new Grid();
        cell.Add(button);
        cell.Add(new HorizontalStackLayout
        {
            Spacing = 4, InputTransparent = true, VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center, Children = { icon, caption }
        });
        if (link == DashboardLink.Workouts)
        {
            workoutButton = button;
            workoutCount = new Label { FontAttributes = FontAttributes.Bold, FontSize = 11, HorizontalTextAlignment = TextAlignment.Center };
            workoutCount.SetDynamicResource(Label.TextColorProperty, "AccentText");
            workoutBadge = new Border
            {
                InputTransparent = true, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start,
                StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
                MinimumWidthRequest = 18, Padding = new Thickness(4, 1), Content = workoutCount
            };
            workoutBadge.SetDynamicResource(BackgroundColorProperty, "Accent");
            cell.Add(workoutBadge);
            UpdateWorkoutBadge();
        }
        return cell;
    }

    private void LinkBarResized(object? sender, EventArgs e)
    {
        var scale = Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
        var mode = DashboardSettings.LinkPresentation(display.LinkStyle, LinkBar.Width, scale);
        foreach (var (icon, caption) in linkLabels)
        {
            icon.IsVisible = mode != DashboardLinkPresentation.Text;
            caption.IsVisible = mode != DashboardLinkPresentation.Icons;
        }
    }


    private async void LinkClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string key } && Enum.TryParse<DashboardLink>(key, out var link))
            await OpenLinkAsync(link);
    }

    private async Task OpenLinkAsync(DashboardLink link)
    {
        switch (link)
        {
            case DashboardLink.Recipes: DashboardRecipesClicked(this, EventArgs.Empty); break;
            case DashboardLink.MealPlan: DashboardPlanClicked(this, EventArgs.Empty); break;
            case DashboardLink.Workouts: DashboardWorkoutsClicked(this, EventArgs.Empty); break;
            case DashboardLink.Shopping: await OpenDiaryPageAsync(() => new ShoppingListPage(diary, catalog, day), PremiumFeature.Shopping); break;
            case DashboardLink.Pantry: await OpenDiaryPageAsync(() => new PantryPage(diary, catalog, day), PremiumFeature.Pantry); break;
            case DashboardLink.NewRecipe: await OpenDiaryPageAsync(() => new RecipeEditorPage(diary, catalog), PremiumFeature.Recipes); break;
            case DashboardLink.Goals: await OpenDiaryPageAsync(() => new GoalCalendarPage(diary, mainNavigation, day), PremiumFeature.Progress); break;
            case DashboardLink.Kitchen: await OpenDiaryPageAsync(() => new KitchenPage(diary, catalog, day, dates: false), PremiumFeature.Pantry); break;
            case DashboardLink.Recap:
                if (opening || !await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
                opening = true;
                try
                {
                    var selected = day;
                    var report = await Task.Run(() => diary.ReadRecapWeek(selected));
                    if (selected == day && Navigation.NavigationStack.LastOrDefault() == this &&
                        PremiumAccess.Allows(PremiumFeature.Progress))
                        await Navigation.PushAsync(new WeeklyReportPage(report, diary, mainNavigation));
                }
                catch (Exception error) when (error is SqliteException or InvalidDataException)
                {
                    await DisplayAlertAsync("Weekly recap", "Couldn’t open this week. Try again.", "OK");
                }
                finally { opening = false; }
                break;
        }
    }

    private async void MoreToolsClicked(object? sender, EventArgs e)
    {
        if (opening || day != displayedDay) return;
        var hidden = display.Order.Except(visibleTools)
            .Where(tool => tool != DashboardShortcut.Water || !display.ShowWaterByCalories).ToArray();
        var choice = await DisplayActionSheetAsync("Diary shortcuts", "Cancel", null,
            [..hidden.Select(DashboardSettings.Label), "Daily nutrition", "Manage foods", "Copy yesterday’s meal", "Arrange shortcuts",
                ..display.MoreLinks.Select(DashboardSettings.Label)]);
        foreach (var link in display.MoreLinks)
            if (choice == DashboardSettings.Label(link)) { await OpenLinkAsync(link); return; }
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
                if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Health)) return;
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
            if (await Task.Run(() => diary.CopyYesterdayMeal(target, meal, foods)) is { } receipt)
            {
                OfferFoodUndo(target, $"Copied {meal} from yesterday", () => diary.UndoBatch(receipt));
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
            if (await Task.Run(() => diary.ChangeLoggedFood(entry, action, meal)) is not { } receipt)
                await DisplayAlertAsync("Entry changed", "Review the updated diary before trying again.", "OK");
            else
            {
                var message = action switch
                {
                    LoggedFoodAction.Duplicate => $"Duplicated food in {entry.Meal}",
                    LoggedFoodAction.Move => $"Moved food to {meal}",
                    _ => $"Deleted food from {entry.Meal}"
                };
                OfferFoodUndo(entry.Day, message, () => diary.UndoBatch(receipt));
                if (meal is not null)
                {
                    expandedMeals.Add(meal);
                    RememberExpansion();
                }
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
