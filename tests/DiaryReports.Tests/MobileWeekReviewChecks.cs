using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileWeekReviewChecks
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("Weekly nutrition review: " + why);
    }

    private static void Seed(DiaryStore diary, DateOnly day)
    {
        MobileMealSwapChecks.Seed(diary, day);
        diary.SaveTargetEdits(default, new(2000, 105, 240, 70));
        diary.SaveHealthAdvisorSettings(new(new(true, 2000), default, Labels: new(FoodAllergens.Peanut, false)));
        var chicken = new RecipeIngredient("Chicken breast", 125, null, null, new Nutrition(205, 36, 0, 5)
        {
            Details = new() { Sodium = 55, SaturatedFat = .5, Fiber = 0, Ingredients = "Chicken" }
        });
        var rice = new RecipeIngredient("Brown rice", 230, null, null, new Nutrition(265, 6, 55, 2)
        {
            Details = new() { Sodium = 5, SaturatedFat = .1, Fiber = 6, Ingredients = "Brown rice" }
        });
        diary.SaveRecipe(new(Guid.NewGuid().ToString("N"), "Chicken & brown rice", 1, 355, [chicken, rice]), false);
        diary.AppendMealDrafts([new(0, day.AddDays(2), "Dinner", "Pasta with tomato sauce", 300, null,
            new Nutrition(435, 14, 77, 8) { Details = new() { Fiber = 3, Sodium = 510, SaturatedFat = 1 } })]);
        diary.ReadShoppingList(MealPlanWeek.Containing(day), refresh: true);
    }

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("cc-week-review-");
        try
        {
            var week = MealPlanWeek.Containing(new(2026, 12, 17));
            var today = week.First;
            var next = today.AddDays(1);
            var last = today.AddDays(2);
            DiaryStore Store(string name) => new(Path.Combine(directory.FullName, name + ".db"));
            var diary = Store("personal");
            WeeklyImprovements Review(WeekFocus focus = WeekFocus.Balanced) =>
                diary.ReadWeeklyImprovements(week, today, focus, WeekMethod.SwapMeals)!;
            Check(Review() == null, "Empty weeks have no changes");
            Seed(diary, today);
            var source = Review();
            var picks = source.Suggest();
            Check(picks.Length == 3 && picks.Select(p => p.Meal.Day).Distinct().Count() == 3 &&
                picks.Select(p => p.To).Distinct().Count() > 1 && picks.All(p => p.To != "Peanut lentil salad"),
                "Offer distinct, allergen-filtered suggestions with at most one meal per day");
            var closer = Review(WeekFocus.Calories);
            var more = closer.Suggest();
            var above = closer with { Days = closer.Days.Select(d => new MealPlanWeekDay(d.Day,
                d.Plan with { Targets = new(270, null, null, null) })).ToArray() };
            Check(more.Length == 3 && more.All(p => p.To == "Chicken & brown rice") &&
                above.Suggest() is [{ To: "Lentil bowl" }, { To: "Lentil bowl" }, { To: "Lentil bowl" }] &&
                Review(WeekFocus.Protein).Suggest().Length == 3 && Review(WeekFocus.Fibre).Suggest().Length == 3 &&
                Review(WeekFocus.Sodium).Suggest().Count(p => p.Reason.Contains("sodium")) == 3 &&
                Review(WeekFocus.SaturatedFat).Suggest().Length == 3,
                "Use daily calorie distance in either direction and comparable nutrient improvements");
            Check(source.Describe(picks[0]).Contains("Daily targets") && source.Describe(picks[0]).Contains("Health Advisor") &&
                source.Describe(picks[0]).Contains("Projected day") && source.Describe(picks[0]).Contains("Partial"),
                "Explain the original portions, projected day, targets and checks");
            Check(diary.ReadWeeklyImprovements(week, next, WeekFocus.Balanced, WeekMethod.SwapMeals)!.Suggest().All(s => s.Meal.Day >= next) &&
                diary.ReadWeeklyImprovements(week, last.AddDays(1), WeekFocus.Balanced, WeekMethod.SwapMeals) == null,
                "Skip past planned meals and other weeks");
            var projected = source.Preview(picks);
            var averages = projected.Averages();
            Check(averages.Single(m => m.Metric == "Calories") is { Count: 3, Old: 386 } &&
                averages.Single(m => m.Metric == "Sodium") is { Count: 2, Old: 386 } &&
                averages.Single(m => m.Metric == "Fibre") is { Count: 2, Old: 1.9 } &&
                !diary.TryImproveWeek(source.Preview([]), today, true), "Average only paired complete days and reject empty selections");
            Console.WriteLine("Android weekly review passed for target distance, focus options, projected days, variety and missing nutrition.");

            var original = diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft).ToArray();
            var logged = diary.ReadDay(today).Single();
            var groceries = diary.ReadShoppingList(week).Items;
            var stock = diary.ReadPantry();
            var partial = source.Preview([picks[1]]);
            var sodium = partial.Averages().Single(m => m.Metric == "Sodium");
            Check(sodium.Count == 2 && sodium.New == (510 + picks[1].Choice.Foods.Single().Nutrition.Details.Sodium) / 2 &&
                partial.Averages().Single(m => m.Metric == "Calories").New ==
                    (385 + 435 + picks[1].Choice.Foods.Single().Nutrition.Calories) / 3,
                "Update averages for the selected meal only, without changing the sodium denominator");
            Check(diary.TryImproveWeek(partial, today, false) && diary.ReadDay(today).Single() == logged &&
                diary.ReadMealPlan(today).Draft.SequenceEqual(original.Where(e => e.Day == today)) &&
                diary.ReadMealPlan(last).Draft.SequenceEqual(original.Where(e => e.Day == last)) &&
                diary.ReadMealPlan(next).Draft.Single().Name == picks[1].To &&
                diary.ReadShoppingList(week).Items.SequenceEqual(groceries) && diary.TryUndoMealSwap(diary.LastMealSwap!),
                "Change exactly one selected date, keep saved list and undo");
            Check(projected.Week.ShoppingChanges(source.Menu.Recipes).Contains("Lentils") &&
                diary.TryImproveWeek(projected, today, true), "Preview and apply different meals in one transaction");
            var action = diary.LastMealSwap!;
            Check(action.Meals.Length == 3 && action.Lists.Length == 1 && diary.ReadPantry().SequenceEqual(stock) &&
                diary.ReadShoppingList(week).Items.Any(i => i.IsManual && i.Name == "Tea") &&
                picks.All(p => diary.ReadMealPlan(p.Meal.Day).Draft.Single().Name == p.To) && diary.ReadDay(today).Single() == logged,
                "Preserve manual rows, logged foods and pantry");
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
                diary.ReadShoppingList(week).Items.SequenceEqual(groceries) &&
                diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft).SequenceEqual(original), "Backup restore and exact one-time Undo");
            Console.WriteLine("Android weekly review passed for selection, pantry, optional shopping updates, backup restore and exact Undo.");

            Check(!diary.TryImproveWeek(projected, next, false), "Refuse stale date after midnight");
            diary.SetProblemFood(new("Usda:172421", "Lentils"), true);
            Check(!diary.TryImproveWeek(projected, today, true) &&
                Review().Suggest().All(p => p.To != "Lentil bowl"), "Exclude Problem Foods in ingredients");
            diary.SetProblemFood(new("Usda:172421", "Lentils"), false);
            var settings = source.Menu.Advisor;
            diary.SaveHealthAdvisorSettings(settings with { Kidney = new(true, null, null, 10) });
            Check(Review().Suggest().Length == 0 && !diary.TryImproveWeek(projected, today, true),
                "Do not exceed active protein limits or substitute a missing sodium label");
            diary.SaveHealthAdvisorSettings(settings with { MealCarbs = new(true, 15) });
            Check(Review().Suggest().Length == 0, "Respect meal carb limits");
            diary.SaveHealthAdvisorSettings(settings);
            Check(diary.TrySaveShoppingItem(week, -1, null, ShoppingItem.Manual("Milk", new(1, "box"))) &&
                !diary.TryImproveWeek(projected, today, true) &&
                diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft).SequenceEqual(original), "Do not replace edited lists");
            var latest = Review();
            var pending = latest.Preview(latest.Suggest());
            diary.Save(logged with { Id = 0, Day = last });
            Check(!diary.TryImproveWeek(pending, today, true) &&
                diary.ReadMealPlanWeek(week).SelectMany(d => d.Draft).SequenceEqual(original), "Recheck every day's logged food");
            latest = Review();
            pending = latest.Preview(latest.Suggest());
            Check(diary.TrySavePantryItem(stock[0], null) && !diary.TryImproveWeek(pending, today, true),
                "A pantry change after preview requires a fresh stock check");
            Console.WriteLine("Android weekly review passed for changed settings and lists, Problem Foods, new logs, date boundaries and care limits.");

            diary = Store("portions");
            MobileMealSwapChecks.Seed(diary, today);
            diary.AppendMealDrafts(diary.ReadMealPlan(next).Draft.Select(f => f with { Id = 0, Day = last, Meal = "Dinner" }).ToArray());
            var lower = Review(WeekFocus.Sodium);
            var all = lower.Suggest();
            var singleDay = lower with { Days = [lower.Days[0]] };
            Check(singleDay.Preview([all[0]]).Averages().Single(m => m.Metric == "Sodium")
                is { Count: 0, Before: "—", After: "—", Change: "—" }, "Never invent data for empty comparisons");
            Check(all.Length == 3 && all.All(p => p.To == "Lentil bowl") && !all[2].Choice.Ready &&
                lower.Preview(all).Week.Supplies.Single(s => s.Name == "Lentils") is { Required: 600, Missing: 200 } &&
                lower.Preview([all[2]]).Week.Supplies.Single(s => s.Name == "Lentils").Ready &&
                Review(WeekFocus.Calories).Suggest().Length == 0, "Share stock, reallocate on deselect and require calorie targets");
            var withReserved = lower.Days.Select(d => d.Day != today ? d : new MealPlanWeekDay(today, d.Plan with
            {
                Draft = d.Draft.Select((f, i) => i == 0 ? f with { LeftoverId = "reserved" } : f).ToArray()
            })).ToArray();
            Check((lower with { Days = withReserved }).Suggest().All(p => p.Meal.Day != today),
                "Skip the entire meal when even one portion is reserved");
            var saved = lower with { Menu = lower.Menu with { Recipes = new Dictionary<string, Recipe>() },
                Focus = WeekFocus.Balanced };
            var dinner = saved.Menu with { Original = all[2].Meal, Plan = saved.Days[2].Plan };
            Check(dinner.Rank(SwapGoal.All[^1], 1).Single().Foods.All(f => f.Meal == "Dinner" && f.Day == last),
                "Saved meal portions follow the selected date and meal, not the first slot");
            Check(diary.TryImproveWeek(lower.Preview(all), today, true), "Apply three changes together");
            var groceryAfter = diary.ReadShoppingList(week).Items;
            diary.AppendMealDrafts([original[0] with { Id = 0, Day = last, Meal = "Dinner" }]);
            Check(!diary.TryUndoMealSwap(diary.LastMealSwap!) && diary.ReadShoppingList(week).Items.SequenceEqual(groceryAfter)
                && diary.ReadMealPlan(today).Draft.Single().Name == "Lentil bowl" && diary.ReadMealPlan(last).Draft.Count == 2,
                "A later competing change prevents partial Undo");
            Console.WriteLine("Android weekly review passed for shared stock, reallocation, reserved leftovers, saved portions and atomic rollback.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(recursive: true);
        }
    }
}
