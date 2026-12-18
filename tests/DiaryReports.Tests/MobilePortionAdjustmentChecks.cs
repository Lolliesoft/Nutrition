using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobilePortionAdjustmentChecks
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("Portion adjustments: " + why);
    }

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("cc-adjust-portions-");
        try
        {
            var week = MealPlanWeek.Containing(new(2026, 12, 17));
            var today = week.First;
            var tomorrow = today.AddDays(1);
            var last = today.AddDays(2);
            DiaryStore Store(string name) => new(Path.Combine(directory.FullName, name + ".db"));
            var diary = Store("adjust");
            MobileMealSwapChecks.Seed(diary, today);
            WeeklyImprovements Review(WeekFocus goal = WeekFocus.Balanced, WeekMethod mode = WeekMethod.AdjustPortions) =>
                diary.ReadWeeklyImprovements(week, today, goal, mode)!;
            var noTarget = Review();
            var lunch = noTarget.AdjustableMeals().Single(m => m.Day == today);
            var editor = noTarget.Editor(lunch)!;
            Check(noTarget.Suggest().Length == 0 && Review(WeekFocus.Calories).Suggest().Length == 0 &&
                editor.Amounts.SequenceEqual(new double?[] { 200, 50 }) && editor.Evaluate(editor.Amounts) is { Allowed: false } &&
                editor.Evaluate([100, 50]) is { Allowed: true } && editor.Evaluate([0, 50]) == null &&
                editor.Evaluate([null, 50]) == null && editor.Evaluate([-2, 50]) == null &&
                editor.Evaluate([double.NaN, 50]) == null && editor.Evaluate([double.PositiveInfinity, 50]) == null &&
                editor.Evaluate([double.MaxValue, 50]) == null && editor.Evaluate([300]) == null,
                "Manual adjustment without targets, reset and invalid amounts");
            Check(Review(WeekFocus.Protein).Suggest().All(p => p.IsAdjustment && p.Choice.Foods[0].Grams > p.Meal.Foods[0].Grams)
                && Review(WeekFocus.Fibre).Suggest().Length == 2 && Review(WeekFocus.Sodium).Suggest().Length == 2 &&
                Review(WeekFocus.SaturatedFat).Suggest().All(p => p.Choice.Foods.All(f => f.Grams is 100 or 25)),
                "Explicit nutrient goals still work when there are no daily targets");
            var goals = new DiaryTargets(320, null, null, null);
            diary.SaveTargetEdits(default, goals);
            var portions = Review(WeekFocus.Calories);
            var picks = portions.Suggest();
            var pick = picks.Single(p => p.Meal.Day == today);
            Check(picks.Length == 2 && picks.All(p => p.IsAdjustment) && pick.Choice.Foods[0].Grams == 150 &&
                pick.Choice.Foods[1].Grams == 50 && pick.Reason.Contains("65 kcal") &&
                portions.Preview([pick]).Averages().Single(a => a.Metric == "Calories")
                    is { Old: 361.5, New: 329, Count: 2, Target: 320, Closer: 32.5 },
                "Fit the whole day with logged food and compare against paired weekly targets");
            editor = portions.Editor(lunch)!;
            var manual = editor.Evaluate([150, 50])!;
            var values = editor.Compare(manual, portions.Fields);
            Check(values.Single(m => m.Metric == "Calories") is { Count: null, Old: 385, New: 320, Closer: 65 }
                && values.Single(m => m.Metric == "Sodium") is { Old: null, New: null, Change: "—" }
                && editor.Evaluate([400, 50])!.Foods[0].Nutrition.Calories == 520 &&
                editor.Evaluate([150, 50])!.Foods.SequenceEqual(manual.Foods) &&
                manual.Foods[0].Nutrition.Details.Sodium == 150 && manual.Foods[1].Nutrition == lunch.Foods[1].Nutrition,
                "Do not scale from previous edits, round nutrients early or count unknown values as zero");
            var largeTarget = portions with { Days = portions.Days.Select(d => new MealPlanWeekDay(d.Day,
                d.Plan with { Targets = new(2000, 100, 230, 80) })).ToArray() };
            Check(largeTarget.Suggest().All(p => p.Choice.Foods.Zip(p.Meal.Foods)
                    .All(pair => pair.First.Grams == 1.5 * pair.Second.Grams)) &&
                Review(WeekFocus.Sodium, WeekMethod.SwapMeals).AdjustableMeals().Length == 0 &&
                Review(WeekFocus.Sodium, WeekMethod.SwapMeals).Suggest().All(p => !p.IsAdjustment) &&
                diary.ReadWeeklyImprovements(week, tomorrow, WeekFocus.Calories, WeekMethod.Balanced)!.Editor(lunch) == null,
                "Cap automated amounts and respect the selected method and past dates");
            Console.WriteLine("Android portion adjustments passed for the three methods, personal targets, daily totals, missing data and manual edits.");

            var original = diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft).ToArray();
            var logged = diary.ReadDay(today).Single();
            var list = diary.ReadShoppingList(week).Items;
            var stock = diary.ReadPantry();
            var blended = Review(WeekFocus.Sodium, WeekMethod.Balanced);
            var swap = blended.Suggest().Single(s => s.Meal.Day == tomorrow);
            var change = blended.Editor(lunch)!.Evaluate([150, 45])!.Pick!;
            var mixed = blended.Preview([change, swap]);
            var keep = portions.Preview([pick]);
            Check(!swap.IsAdjustment && mixed.Week.Changes.Length == 2 && diary.TryImproveWeek(keep, today, false) &&
                diary.ReadShoppingList(week).Items.SequenceEqual(list) && diary.TryUndoMealSwap(diary.LastMealSwap!),
                "Mix methods in Balanced and allow list refresh to be skipped");
            Check(diary.TryImproveWeek(mixed, today, true), "Apply manual and swap together");
            var action = diary.LastMealSwap!;
            Check(action.IncludesPortions && action.Meals.Length == 2 && action.Lists.Length == 1 &&
                diary.ReadMealPlan(today).Draft.Select(f => f.Grams).SequenceEqual(new double?[] { 150, 45 }) &&
                diary.ReadMealPlan(tomorrow).Draft.Single().Name == swap.To && diary.ReadDay(today).Single() == logged &&
                diary.ReadPantry().SequenceEqual(stock) && !diary.ReadShoppingList(week).PlanChanged &&
                diary.ReadShoppingList(week).Items.Any(i => i.IsManual && i.Name == "Tea"), "Apply only the selected edits");
            using var archive = new MemoryStream();
            diary.ExportBackup(archive, directory.FullName, DateTimeOffset.UtcNow);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, directory.FullName);
            var restored = Store("restored");
            restored.RestoreAndroidBackup(prepared, directory.FullName, null);
            Check(restored.ReadMealPlanWeek(week).SelectMany(d => d.Draft)
                    .SequenceEqual(diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft)) &&
                restored.ReadShoppingList(week).Items.SequenceEqual(diary.ReadShoppingList(week).Items) &&
                restored.LastMealSwap == null && diary.TryUndoMealSwap(action) && !diary.TryUndoMealSwap(action) &&
                diary.ReadShoppingList(week).Items.SequenceEqual(list) &&
                diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft).SequenceEqual(original), "Backup restore and exact Undo");
            Console.WriteLine("Android portion adjustments passed for mixed weekly edits, grocery choices, Android backup restore and Undo.");

            Check(!diary.TryImproveWeek(keep, tomorrow, false), "Expired date");
            var tampered = pick with { Choice = pick.Choice with
                { Foods = [pick.Choice.Foods[0] with { Nutrition = default }, pick.Choice.Foods[1]] } };
            Check(!diary.TryImproveWeek(keep with { Selected = [tampered] }, today, false) &&
                !diary.TryImproveWeek(keep with { Selected = [pick, pick] }, today, false), "Validate each selection against the database");
            diary.SaveHealthAdvisorSettings(new(default, default, MealCarbs: new(true, 20)));
            var over = Review().Editor(lunch)!.Evaluate([100, 50])!;
            Check(!over.Allowed && over.Checks.Alerts.Count > 0 && !diary.TryImproveWeek(keep, today, false),
                "Check logged carbs with adjusted foods and refuse obsolete previews");
            diary.SaveHealthAdvisorSettings(default);
            diary.SetProblemFood(new("Usda:168878", "Rice"), true);
            Check(Review().AdjustableMeals().Length == 0, "Protect Problem Foods");
            diary.SetProblemFood(new("Usda:168878", "Rice"), false);
            var reserved = lunch with { Foods = [lunch.Foods[0] with { LeftoverId = "reserved" }, lunch.Foods[1]] };
            var plan = portions.Days.Single(d => d.Day == today).Plan;
            Check(PortionAdjustment.Create(portions.Menu with { Original = reserved, Plan = plan with { Draft = reserved.Foods } }) == null,
                "Do not adjust any part of a reserved meal");
            diary.SaveTargetEdits(goals, new(600, null, null, null));
            Check(!diary.TryImproveWeek(keep, today, false), "Targets changed");
            var fresh = Review();
            var pending = fresh.Preview(fresh.Suggest());
            Check(diary.TrySaveShoppingItem(week, -1, null, ShoppingItem.Manual("Milk", new(1, "box"))) &&
                !diary.TryImproveWeek(pending, today, true) &&
                diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft).SequenceEqual(original), "Updated shopping list stays intact");
            Console.WriteLine("Android portion adjustments passed for changed targets, altered selections, active limits, reserved meals and stale shopping lists.");

            var recipe = diary.ReadRecipes().Single(r => r.Name == "Lentil bowl");
            var dinner = recipe.ForPlannedMeal(last, "Dinner", recipe.BatchNutrition, 1)!;
            var breakfast = recipe.ForDiary(last, "Breakfast", recipe.BatchNutrition, 300, PortionUnit.Grams);
            diary.AppendMealDrafts([dinner, breakfast]);
            var recipes = Review();
            var slots = recipes.AdjustableMeals().Where(m => m.Day == last).ToArray();
            var servings = recipes.Editor(slots.Single(m => m.Meal == "Dinner"))!;
            var grams = recipes.Editor(slots.Single(m => m.Meal == "Breakfast"))!;
            var half = servings.Evaluate([.5])!.Pick!;
            var byWeight = grams.Evaluate([150])!.Pick!;
            Check(half.Choice.Foods.Single() is { Grams: null, Quantity: .5, Nutrition.Calories: 133.5 }
                && byWeight.Choice.Foods.Single() is { Grams: 150, Quantity: null, Nutrition.Calories: 133.5 } &&
                half.Choice.Ingredients.Single(i => i.Name == "Lentils").Grams == 100 &&
                byWeight.Choice.Ingredients.Single(i => i.Name == "Broccoli").Grams == 50,
                "Use recipe units for nutrition and ingredient amounts");
            var recipePreview = recipes.Preview([half]);
            Check(recipePreview.Week.Supplies.Single(i => i.Name == "Lentils").Required == 300 &&
                diary.TryImproveWeek(recipePreview, today, true) &&
                diary.ReadMealPlan(last).Draft.Single(f => f.Meal == "Dinner").Quantity == .5 &&
                diary.ReadRecipes().Single(r => r.Id == recipe.Id).Servings == 4 &&
                diary.TryUndoMealSwap(diary.LastMealSwap!), "Save servings without editing the recipe");
            diary.SaveRecipe(recipe with { Servings = 5 }, true);
            Check(Review().AdjustableMeals().All(m => m.Meal != "Dinner") && !diary.TryImproveWeek(recipePreview, today, true),
                "Reject changed recipes and preserve the original nutrition snapshot");
            Console.WriteLine("Android portion adjustments passed for fractional servings, cooked grams, grocery quantities and edited recipes.");

            diary = Store("unmeasured");
            var serving = new DiaryEntry(0, today, "Breakfast", "Homemade toast", null, null, new(120, 4, 20, 2)
            {
                Details = new() { Ingredients = "Bread, peanut butter", Sodium = 90, Fiber = 2 }
            }) { Quantity = 1, Serving = "1 slice" };
            var fixedFood = new DiaryEntry(0, today, "Breakfast", "Quick entry", null, null, new(30, null, null, null));
            diary.AppendMealDrafts([serving, fixedFood, fixedFood with { Meal = "Snacks" }]);
            var custom = Review();
            var breakfastOnly = custom.AdjustableMeals().Single();
            var customEditor = custom.Editor(breakfastOnly)!;
            var moreToast = customEditor.Evaluate([1.5, null])!;
            Check(breakfastOnly.Meal == "Breakfast" && custom.Suggest().Length == 0 &&
                customEditor.Evaluate([1.5, 1]) == null && moreToast.Allowed && moreToast.Foods[1] == fixedFood &&
                moreToast.Foods[0] is { Quantity: 1.5, Serving: "1 slice", Nutrition.Calories: 180, Nutrition.Details.Fiber: 3 } &&
                customEditor.Compare(moreToast, custom.Fields).Single(v => v.Metric == "Calories")
                    is { Old: 180, New: 240, Target: null, Closer: null },
                "Keep unmeasured foods unchanged while editing a custom serving");
            var breakfastPreview = custom.Preview([moreToast.Pick!]);
            Check(diary.TryImproveWeek(breakfastPreview, today, false) &&
                diary.ReadMealPlan(today).Draft.Single(f => f.Name == serving.Name).Quantity == 1.5 &&
                diary.TryUndoMealSwap(diary.LastMealSwap!), "Support manual amounts without a personal target");
            diary.SaveHealthAdvisorSettings(new(new(true, 2000), default));
            Check(Review().Editor(breakfastOnly)!.Evaluate([1.5, null]) is { Allowed: false }
                && !diary.TryImproveWeek(breakfastPreview, today, false), "Missing sodium prevents a change with an active sodium limit");
            diary.SaveHealthAdvisorSettings(new(default, default, Labels: new(FoodAllergens.Peanut, false)));
            Check(Review().AdjustableMeals().Length == 0 && !diary.TryImproveWeek(breakfastPreview, today, false),
                "Exclude matching allergens before selection and at commit");
            Console.WriteLine("Android portion adjustments passed for mixed serving sizes, manual-only editing, allergen matches and incomplete labels.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }
}
