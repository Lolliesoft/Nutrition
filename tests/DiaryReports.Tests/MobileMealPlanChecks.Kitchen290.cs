using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckKitchen290(string folder, DateOnly day)
    {
        var store = new DiaryStore(Path.Combine(folder, "kitchen290.sqlite"));
        foreach (var name in Enum.GetValues<DashboardPreset>())
        {
            var preset = DashboardSettings.Preset(name);
            Require(preset.IsValid && preset.MoreLinks.Contains(DashboardLink.NewRecipe),
                $"All {name} destinations are reachable.");
            store.SaveDashboardSettings(preset);
            var saved = store.ReadDashboardSettings();
            Require(saved.Links.SequenceEqual(preset.Links) && saved.Sections.SequenceEqual(preset.Sections)
                && saved.LinkStyle == preset.LinkStyle && saved.Hidden.SequenceEqual(preset.Hidden), "Restore each layout.");
        }
        var kitchen = DashboardSettings.Preset(DashboardPreset.Kitchen);
        Require(kitchen.Links.SequenceEqual([DashboardLink.Recipes, DashboardLink.Pantry, DashboardLink.Shopping])
            && kitchen.MoreLinks.Contains(DashboardLink.Workouts), "Keep the full workout library available.");
        store.SaveDashboardSettings(kitchen with { Links = [DashboardLink.NewRecipe, DashboardLink.Kitchen, DashboardLink.Pantry] });
        var custom = store.ReadDashboardSettings();
        Require(custom.Links is [DashboardLink.NewRecipe, DashboardLink.Kitchen, DashboardLink.Pantry]
            && !custom.MoreLinks.Contains(DashboardLink.NewRecipe) && custom.MoreLinks.Contains(DashboardLink.Recipes),
            "A custom shortcut opens the editor while keeping the full library accessible.");
        store.SaveDashboardSettings(kitchen with { ExpandedMeals = ["Lunch"] });

        var week = MealPlanWeek.Containing(day);
        PantryItem Stock(string name, double amount, string unit, double threshold) =>
            new(Guid.NewGuid().ToString("N"), name, amount, unit, PantryLocation.Cupboard, threshold);
        var tea = Stock("Tea", 0, "each", 1);
        var oats = Stock("Oats", 0.1, "kg", 0.2);
        var rice = Stock("Rice", 0, "g", 0);
        var milk = Stock("Milk", 0, "L", 0);
        foreach (var row in new[] { tea, oats, rice, milk, Stock("OATS", 250, "g", 0) with { BestBefore = day.AddDays(2) } })
            Require(store.TrySavePantryItem(null, row), "Add a pantry batch.");
        var first = store.ReadKitchenOverview(day, day);
        Require(first.Low == 4 && first.Dates == 1 && first.ToBuy == 0 &&
            first.Refills().Single(r => r.Item.Id == oats.Id) is { Batches: 2 } group && Math.Abs(group.Total - .35) < 1e-8,
            "Combine compatible stock across locations and surface dates.");

        DiaryEntry Food(string name, double? calories) => new(0, day, "Breakfast", name, 100, null, new Nutrition(calories, 4, 16, 3));
        store.AppendMealDrafts([Food("Rice", 300)]);
        var forecast = store.ReadKitchenOverview(day, day);
        Require(forecast.ToBuy == 1 && forecast.Refills().Single(r => r.Item == rice).OnList != null
            && !store.TryRestock(first, new Dictionary<string, double> { [tea.Id] = 1 }), "Reject stale preview after a draft edit.");
        store.AppendMealDrafts([Food("Bread", 250)]);
        var before = store.ReadKitchenOverview(day, day);
        Require(before.ToBuy == 2 && !before.PlanChanged, "Browsing recipes must not freeze the first shopping list.");
        var have = ShoppingItem.Manual("MILK", new(1, "L")) with { State = ShoppingState.Have };
        Require(store.ReadShoppingList(week).Items.Count == 2 && store.TrySaveShoppingItem(week, -1, null, have),
            "Add a manual grocery in Have.");
        var review = store.ReadKitchenOverview(day, day);
        Require(!store.TryRestock(review, new Dictionary<string, double> { [tea.Id] = 1, [milk.Id] = 2 })
            && !store.TryRestock(review, new Dictionary<string, double> { [tea.Id] = double.NaN })
            && store.ReadShoppingList(week).Items.Count == 3, "An invalid or duplicate row blocks the entire batch.");
        var basket = new Dictionary<string, double> { [tea.Id] = 1, [oats.Id] = .75 };
        Require(store.TrySavePantryItem(tea, tea with { LowAt = 2 }) && !store.TryRestock(review, basket),
            "Reject changed pantry stock during review.");
        review = store.ReadKitchenOverview(day, day);
        Require(store.TryRestock(review, basket) && !store.TryRestock(review, basket), "Apply a restock once.");
        var updated = store.ReadKitchenOverview(day, day);
        Require(updated.ToBuy == 4 && updated.Groceries.Count == 5 && updated.Groceries.Contains(have)
            && updated.Pantry.SequenceEqual(review.Pantry) && store.ReadMealPlan(day).Draft.Count == 2
            && store.ReadKitchenOverview(day.AddDays(7), day).ToBuy == 0, "Keep stock, drafts, purchased states and other weeks independent.");
        var coffee = Stock("Coffee", 0, "g", 50);
        Require(store.TrySavePantryItem(null, coffee), "New low stock outside existing groceries.");
        var staleBasket = store.ReadKitchenOverview(day, day);
        var savedItem = updated.Groceries[0];
        Require(store.TryToggleShoppingItem(week, 0, savedItem), "Mark an item as purchased.");
        Require(!store.TryRestock(staleBasket, new Dictionary<string, double> { [coffee.Id] = 75 })
            && store.ReadKitchenOverview(day, day).Groceries[0].IsChecked,
            "A purchase made while the review is open must not be reverted.");
        store.AppendMealDrafts([Food("Peas", 100)]);
        var revised = store.ReadKitchenOverview(day, day);
        Require(revised.PlanChanged && revised.ToBuy == 3 && revised.Groceries[0].IsChecked,
            "A changed plan signals review instead of replacing shopping edits.");

        store.SaveTargetEdits(default, new DiaryTargets(2000, 110, 230, 70));
        store.SaveWaterGoal(2000);
        store.SaveWater(new WaterEntry(0, day, 1200, 620));
        store.Save(Food("Porridge", 1650));
        var home = store.ReadHomeOverview(day);
        Require(home.Energy is { State: EnergyState.Near, Balance: 350 } && home.Caption == "kcal left"
            && home.Water.GoalRatio == .6 && home.Drink == "250 mL" && home.Food.Protein.Logged.Subtotal == 4,
            "Widget counts logged portions only, using the same water preset and targets.");
        store.SaveWaterUnit(WaterUnit.FluidOunces);
        var imperial = store.ReadHomeOverview(day);
        Require(imperial.Water.Unit == WaterUnit.FluidOunces
            && imperial.Drink == WaterUnit.FluidOunces.Format(237)
            && imperial.WaterTotal == WaterUnit.FluidOunces.Format(1200),
            "The quick action uses the same serving and display units as the dashboard.");
        var change = store.StepWater(day, true, new TimeOnly(14, 30), imperial.Water);
        Require(change != null && store.ReadHomeOverview(day).Water.Millilitres == 1437
            && store.UndoWaterStep(change) && !store.UndoWaterStep(change)
            && store.ReadHomeOverview(day).Water.Millilitres == 1200, "Undo only the latest widget change once.");
        store.Save(Food("Fruit", 400));
        Require(store.ReadHomeOverview(day).Caption == "kcal over", "Widget distinguishes over from remaining.");
        store.Save(Food("Unknown", null));
        Require(store.ReadHomeOverview(day) is { Caption: "kcal partial", Energy.State: EnergyState.Unknown }
            && store.ReadHomeOverview(day.AddDays(1)) is { Water.Millilitres: 0, Food.Calories.Logged.EntryCount: 0 },
            "Unknown food values do not turn into confident balances and days stay separate.");

        using var stream = new MemoryStream();
        store.ExportBackup(stream, folder, DateTimeOffset.UtcNow);
        stream.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(stream, folder);
        var restored = new DiaryStore(Path.Combine(folder, "kitchen290-restored.sqlite"));
        restored.RestoreAndroidBackup(preview, folder, null);
        var links = restored.ReadDashboardSettings();
        Require(links.Links.SequenceEqual(kitchen.Links) && links.ExpandedMeals is ["Lunch"]
            && restored.ReadKitchenOverview(day, day).Groceries.SequenceEqual(revised.Groceries)
            && restored.ReadHomeOverview(day).Water.Millilitres == 1200, "Kitchen layout, stock and shopping survive Android restore.");
        Console.WriteLine("Android 0.7.290 recipe hub, restock, layout presets, home totals and backup passed.");
    }
}
