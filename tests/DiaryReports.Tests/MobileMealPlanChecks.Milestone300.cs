using CalorieContext.Core;
using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckMilestone300(string folder, DateOnly day)
    {
        foreach (var width in new[] { 96f, 159, 200, 217, 320, 519 })
        foreach (var height in new[] { 78f, 86, 92, 105, 115 })
        {
            var (radius, stroke, baseline) = ArcLayout.Fit(width, height);
            Require(radius > 0 && stroke >= 8 && baseline + stroke / 2 <= height - 1
                && baseline - radius - stroke / 2 >= 1 && radius + stroke / 2 <= width / 2 - 1,
                "Calorie arc and rounded tips stay inside the view.");
        }
        var options = new WidgetOptions { Totals = true, Consumed = true, Fat = false, DrinkMl = 375,
            Actions = [WidgetAction.Check, WidgetAction.Water] };
        var reread = WidgetOptions.Decode(options.Encode());
        Require(reread.Totals && !reread.Fat && reread.Consumed && reread.Amount(WaterUnit.FluidOunces) == 375
            && reread.Actions.SequenceEqual(options.Actions), "Widget options persist independently.");
        Require(!WidgetOptions.Decode(null).Totals && !WidgetOptions.Decode("{").Totals
            && !WidgetOptions.Decode("""{"Totals":true,"Actions":[1,1]}""").Totals
            && !(options with { DrinkMl = 0 }).Valid && !(options with { Actions = [] }).Valid,
            "Missing or invalid widget settings fail closed.");
        Require(new WidgetInstance(1, HomeWidgetKind.Daily, 200, 135).Compact
            && !new WidgetInstance(1, HomeWidgetKind.Daily, 280, 160).Compact
            && new WidgetInstance(2, HomeWidgetKind.Compact, 300, 160).Compact, "Resize by available width.");
        var small = new WidgetInstance(3, HomeWidgetKind.Daily, 160, 125);
        var full = new WidgetInstance(3, HomeWidgetKind.Daily, 314, 142);
        Require(small.SideRing("880", "kcal left", 1, true) && !small.SideRing("880", "kcal left", 1, false)
            && !full.SideRing("880", "kcal left", 1, true) && full.SideRing("1,320", "kcal logged", 1, true)
            && full.SideRing("880", "kcal left", 1.3f, true), "Move the ring clear of long labels and larger text.");
        var diary = new DiaryStore(Path.Combine(folder, "milestone300.sqlite"));
        var week = MealPlanWeek.Containing(day);
        var water = diary.ReadWaterDay(day);
        var added = diary.StepWater(day, true, new(11, 20), water, 375);
        Require(added?.Delta == 375 && diary.StepWater(day, true, new(11, 21), water, 375) == null &&
            diary.UndoWaterStep(added) && diary.StepWater(day, true, new(11, 20), water, 0) == null,
            "Custom widget serving and stale double tap.");
        diary.SaveTargetEdits(default, new DiaryTargets(2000, 110, 230, 70));
        var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Soup", 2, 500,
            [new RecipeIngredient("Peas", 100, null, null, new Nutrition(300, 10, 26, 5))]);
        diary.SaveRecipe(recipe, false);
        var copy = recipe.AsVariation("Soup for two");
        diary.SaveRecipe(copy, false, source: recipe);
        diary.Save(recipe.ForDiary(day, "Lunch", recipe.BatchNutrition, 1, PortionUnit.Servings));
        diary.Save(copy.ForDiary(day.AddDays(1), "Dinner", copy.BatchNutrition, 1, PortionUnit.Servings));
        diary.AppendMealDrafts([copy.ForDiary(day, "Dinner", copy.BatchNutrition, 1, PortionUnit.Servings)]);
        Require(diary.ReadRecipes().Count == 2 && diary.RecentRecipeDays(day).Single().Key == recipe.Id,
            "Recent recipes only include actual past or current diary logs.");
        var totals = diary.ReadHomeOverview(day);
        Require(totals.Display(true) == (150d.ToString("N0"), "kcal logged") &&
            totals.Display(false) == (1850d.ToString("N0"), "kcal left"), "Both energy modes ignore planned meals.");
        Require(diary.ReadDailyOverview(day, day).NextMeal == null, "Optional plan card starts off.");
        diary.SaveDashboardSettings(DashboardSettings.Preset(DashboardPreset.Kitchen));
        Require(diary.ReadDailyOverview(day, day).NextMeal?.Name == "Dinner", "Next plan uses a remaining draft.");

        _ = diary.ReadShoppingList(week);
        ShoppingItem Add(string name, double amount, ShoppingState state = ShoppingState.ToBuy)
        {
            var row = ShoppingItem.Manual(name, new(amount, "g")) with { State = state };
            Require(diary.TrySaveShoppingItem(week, -1, null, row), "Add grocery.");
            return row;
        }
        var oats = Add("Oats", 100);
        var rice = Add("Rice", 50);
        var bread = Add("Bread", 75, ShoppingState.Purchased);
        var flour = Add("Flour", 300, ShoppingState.Have);
        var apples = Add("Apple", 300);
        Add("Apple", 85);
        var before = diary.ReadShoppingList(week).Items;
        var sheet = GrocerySheet.Decode(diary.ShoppingEstimate(week, before).Encode());
        GroceryLine Line(string name) => sheet.Lines.Single(l => l.Name == name);
        var offer = new PackageOptions(new GroceryPack(250, 3.75m));
        var original = Line("Oats");
        var edit = new GroceryEdit(original, GroceryEdit.EditedLine(original, "250", offer), true);
        var changes = new GroceryChanges(1, week.First, week.Last, [edit,
            new(Line("Rice"), Line("Rice") with { Amount = 80 }, false), new(Line("Apple"), Line("Apple"), true)]);
        Require(!(changes with { Edits = [edit, edit] }).Valid && !(edit with { After = edit.After with { Unit = "kg" } }).Valid,
            "Reject duplicate or re-keyed edits.");
        var reply = GroceryChanges.Decode(changes.Encode());
        try { GroceryChanges.Decode(sheet.Encode()); throw new Exception("Accepted a list as a reply."); }
        catch (InvalidDataException) { }
        try { diary.PreviewChanges(new(week.First.AddDays(7), week.Last.AddDays(7)), reply); throw new Exception("Accepted another week."); }
        catch (InvalidDataException) { }
        var review = diary.PreviewChanges(week, reply);
        Require(review.Rows[0].Available && !review.Rows[2].Available && !diary.ApplyGroceryChanges(review, [0, 2])
            && diary.ReadShoppingList(week).Items.SequenceEqual(before)
            && diary.ShoppingEstimate(week, before).Lines.Single(l => l.Name == "Oats").Packs == null,
            "Blocked combined item rolls back both earlier price and shopping edits.");
        var riceIndex = before.ToList().IndexOf(rice);
        var local = rice with { Amount = 90 };
        Require(diary.TrySaveShoppingItem(week, riceIndex, rice, local) && !diary.ApplyGroceryChanges(review, [0]),
            "Changed list requires a fresh review.");
        review = diary.PreviewChanges(week, reply);
        Require(review.Rows[1].Conflict && diary.ApplyGroceryChanges(review, [0]) && !diary.ApplyGroceryChanges(review, [0]),
            "Conflicts can be left untouched and stale replies cannot replay.");
        var bought = diary.ReadShoppingList(week).Items.Single(i => i.Name == "Oats");
        Require(bought.IsChecked && bought.Amount == 250 && diary.ReadShoppingList(week).Items.Contains(local)
            && !diary.PreviewChanges(week, reply).Rows[0].Available, "Only selected edits change the list.");
        var pending = diary.PreviewChanges(week, reply);
        Require(diary.SaveGroceryPacks(Line("Rice"), offer) && !diary.ApplyGroceryChanges(pending, [1]),
            "Prices changed since review must interrupt an import.");
        var approved = diary.PreviewChanges(week, reply);
        Require(approved.Rows[1].Conflict && diary.ApplyGroceryChanges(approved, [1])
            && diary.ReadShoppingList(week).Items.Contains(local with { Amount = 80 })
            && diary.ShoppingEstimate(week, [local]).Lines.Single().Packs == offer
            && !diary.PreviewChanges(week, reply).Rows[1].Available,
            "Accepting a quantity conflict keeps independent local price changes and reimport is idempotent.");
        var priceOnly = new GroceryChanges(1, week.First, week.Last, [
            new(Line("Rice") with { Amount = 80, Packs = offer }, Line("Rice") with { Amount = 80 }, false)]);
        Require(diary.ApplyGroceryChanges(diary.PreviewChanges(week, priceOnly), [0])
            && diary.ShoppingEstimate(week, [local]).Lines.Single().Packs == null,
            "Explicit price removal updates the future estimate without touching other items.");
        try { GroceryChanges.Decode(new byte[GrocerySheet.ByteLimit + 1]); throw new Exception("Oversize reply accepted."); }
        catch (InvalidDataException) { }
        try { GroceryEdit.EditedLine(original, "-10", null); throw new Exception("Negative quantity accepted."); }
        catch (InvalidDataException) { }
        Require(!diary.StockPurchases(week, [(bread, PantryLocation.Freezer), (flour, PantryLocation.Cupboard)])
            && diary.ReadPantry().Count == 0, "Skip Have and roll back the entire stale batch.");
        Require(diary.StockPurchases(week, [(bread, PantryLocation.Freezer), (bought, PantryLocation.Cupboard)])
            && !diary.StockPurchases(week, [(bread, PantryLocation.Freezer)]) && diary.ReadPantry().Count == 2,
            "Bulk stock preserves locations and never repeats an existing purchase.");
        using var stream = new MemoryStream();
        diary.ExportBackup(stream, folder, DateTimeOffset.UtcNow);
        stream.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(stream, folder);
        var restored = new DiaryStore(Path.Combine(folder, "milestone300-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, null);
        Require(restored.ReadDashboardSettings() is { KitchenCard: true, NextMealCard: true }
            && restored.ReadPantry().SequenceEqual(diary.ReadPantry())
            && restored.ReadShoppingList(week).Items.SequenceEqual(diary.ReadShoppingList(week).Items)
            && restored.ShoppingEstimate(week, [oats]).Lines.Single().Packs == offer
            && restored.RecentRecipeDays(day).Single().Key == recipe.Id, "Backup restores kitchen, prices, recipes and preferences.");
        Console.WriteLine("Android 0.7.300 arc, widget options, recipe history, bulk pantry, grocery reply and backup passed.");
    }
}
