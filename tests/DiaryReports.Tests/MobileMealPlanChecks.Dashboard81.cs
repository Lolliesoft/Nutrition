using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckDashboardPreferences(string folder)
    {
        var path = Path.Combine(folder, "dashboard81.sqlite");
        var diary = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 15);
        var start = diary.ReadDailyOverview(day, day);
        Require(start.Dashboard is { RememberMeals: true, RememberNutrition: true, ShowNutrients: false, ExpandedMeals: null }
            && start.Dashboard.ShowWaterByCalories
            && start.Dashboard.Visible(296).SequenceEqual([DashboardShortcut.Barcode, DashboardShortcut.Notes, DashboardShortcut.CheckIn,
                DashboardShortcut.Fasting, DashboardShortcut.CopyDay]),
            "Water by calories keeps five shortcuts and More on a 320 dp phone with side margins.");
        var legacy = System.Text.Json.JsonSerializer.Deserialize(
            """{"Order":[3,0,1,2,4,5],"Hidden":[2]}""", DiaryJsonContext.Default.DashboardSettings)!;
        Require(legacy.ShowWaterByCalories && legacy.Visible(296).SequenceEqual([DashboardShortcut.Barcode,
                DashboardShortcut.Notes, DashboardShortcut.Fasting, DashboardShortcut.CopyDay]) &&
            !(legacy with { Hidden = [DashboardShortcut.Water] }).ShowWaterByCalories,
            "Preserve existing shortcut order and deliberate hiding when upgrading an older Dashboard.");
        CheckDashboard281(folder, day);
        CheckKitchen290(folder, day);
        CheckMilestone300(folder, day);
        CheckStability310(folder, day);
        CheckReadiness318(folder, day);
        CheckStreakAchievements(folder, day);
        var settings = start.Dashboard with
        {
            Hidden = [DashboardShortcut.Notes], Order = start.Dashboard.Order.Reverse().ToArray(), WaterInShortcutRow = true,
            ExpandedMeals = ["Lunch", "Snacks"], MedicationsExpanded = true, ShowNutrients = true, AdvisorAlerts = true
        };
        RequireThrows<ArgumentException>(() => diary.SaveDashboardSettings(settings with { Order = [DashboardShortcut.Water, DashboardShortcut.Water] }),
            "Reject duplicate shortcuts.");
        diary.SaveDashboardSettings(settings);
        diary.SaveDiaryNutrients([DiaryNutrient.Optional[0], DiaryNutrient.Optional[3]]);
        var soup = new DiaryEntry(0, day.AddDays(-1), "Lunch", "Soup", 125, null,
            new Nutrition(110, 8, 10, 4) { Details = new NutritionDetails { Sodium = 215, Potassium = 15 } });
        diary.Save(soup);
        diary.Save(soup with { Meal = "Dinner", Name = "Salad" });
        diary.Save(soup with { Day = day, Meal = "Breakfast", Name = "Crackers" });
        diary.AppendMealDrafts([soup with { Day = day, Name = "Broth" }]);
        diary.SetProblemFood(new(ProblemFood.KeyFor(soup)!, "Soup"), true);
        diary.SaveHealthAdvisorSettings(new(new(true, 500), default, default));
        var dashboard = diary.ReadDailyOverview(day, day);
        Require(dashboard.YesterdayMeals.SetEquals(["Lunch", "Dinner"]) && dashboard.Dashboard.Visible(320).First() == DashboardShortcut.CopyDay
            && !dashboard.Dashboard.ShowWaterByCalories && dashboard.Dashboard.Visible(600).Contains(DashboardShortcut.Water)
            && !dashboard.Dashboard.Visible(600).Contains(DashboardShortcut.Notes), "Use only logged meals and honor order and hidden shortcuts.");
        var yesterday = diary.ReadDay(day.AddDays(-1)).Where(f => f.Meal == "Lunch").ToArray();
        Require(!diary.CopyYesterdayMeal(day, "Dinner", yesterday)
            && !diary.CopyYesterdayMeal(day, "Lunch", [yesterday[0] with { Name = "Stale" }])
            && !diary.CopyYesterdayMeal(DateOnly.MinValue, "Lunch", yesterday)
            && diary.CopyYesterdayMeal(day, "Lunch", yesterday), "Copy only the reviewed meal from the previous date.");
        var copied = diary.ReadDay(day).Single(f => f.Meal == "Lunch");
        dashboard = diary.ReadDailyOverview(day, day);
        Require(copied.Id != yesterday[0].Id && copied.Nutrition == soup.Nutrition && diary.ReadDay(day).Count == 2
            && dashboard.Food.ExtraNutrients[0].Logged.Subtotal == 430
            && dashboard.Projection!.ExtraNutrients[0].Logged.Subtotal == 645
            && dashboard.ConsumedReview!.Alerts.Count == 1 && dashboard.ProjectedReview!.Alerts.Count == 2,
            "Separate projected and logged alerts, retain nutrition and append to the day.");
        Require(diary.ChangeLoggedFood(copied with { IsProblemFood = true }, LoggedFoodAction.Duplicate)
            && diary.ChangeLoggedFood(copied, LoggedFoodAction.Move, "Dinner")
            && !diary.ChangeLoggedFood(copied, LoggedFoodAction.Delete), "Reject changes to a stale meal entry.");
        var duplicate = diary.ReadDay(day).Single(f => f.Meal == "Lunch");
        Require(duplicate.Id != copied.Id && diary.ChangeLoggedFood(duplicate, LoggedFoodAction.Delete)
            && diary.ReadDay(day).Single(f => f.Id == copied.Id).Meal == "Dinner" && diary.ReadMealPlan(day).Draft.Count == 1,
            "Move preserves identity, duplicate gets a new identity, delete leaves plans alone.");
        diary.FavoritePortion(copied);
        diary.FavoritePortion(copied);
        var custom = diary.ReadCustomFoods().Single();
        Require(diary.ReadFavoriteState(FoodFavorite.ForCustom(custom.Id)) == true && custom.PerServing == copied.Nutrition,
            "An unlinked manual portion can be made a favorite without duplicate library foods.");
        using var stream = new MemoryStream();
        diary.ExportBackup(stream, folder, DateTimeOffset.UtcNow);
        stream.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(stream, folder);
        var restored = new DiaryStore(Path.Combine(folder, "dashboard81-restored.sqlite"));
        restored.RestoreAndroidBackup(preview, folder, null);
        var prefs = restored.ReadDashboardSettings();
        Require(prefs.Order.SequenceEqual(settings.Order) && prefs.Hidden.SequenceEqual(settings.Hidden)
            && prefs.WaterInShortcutRow && prefs.ExpandedMeals!.SequenceEqual(settings.ExpandedMeals!) && prefs.MedicationsExpanded && prefs.ShowNutrients && prefs.AdvisorAlerts
            && restored.ReadDiaryNutrients().Count == 2, "Restore display settings and selected nutrients from an Android backup.");
        restored.SaveDashboardSettings(prefs with { ExpandedMeals = [], AdvisorAlerts = false });
        var collapsed = restored.ReadDailyOverview(day, day);
        Require(collapsed.Dashboard.ExpandedMeals is [] && collapsed.ProjectedReview is null && collapsed.ConsumedReview is null,
            "Keep explicit collapse-all and respect the optional alert switch.");
        RunSql(path, "UPDATE settings SET value = 'broken' WHERE key = 'dashboard_display';");
        Require(diary.ReadDailyOverview(day, day).Dashboard.ExpandedMeals == null, "An invalid setting does not hide the diary.");
        Console.WriteLine("Android Dashboard preferences, copying, entry actions, Advisor modes and backup passed.");
    }

    private static void CheckWeightComparison()
    {
        var day = new DateOnly(2026, 12, 15);
        var initial = new WeightCheckIn(day, 177, WeightUnit.Pounds);
        double kg = initial.AmountIn(WeightUnit.Kilograms);
        var status = new BodyProfileStatus(new(TargetKg: 68, BaselineKg: kg), initial);
        Require(status.GoalFraction is 0d && !double.IsNegative(status.GoalFraction.Value), "Loss targets must format zero without a minus sign.");
        var first = new DatedReading(day.AddDays(-2), 190);
        var last = new DatedReading(day, initial.Amount);
        var middle = new DatedReading(day.AddDays(-1), 180);
        var change = WeightComparison.Between(last, first);
        Require(change.Change == -13 && Math.Round(change.Percentage, 2) == -6.84 && change.From == first
            && WeightComparison.Between(last, last).Single, "Compare in date order regardless of drag direction.");
        var equal = WeightComparison.Between(first, last with { Value = 189.9999 });
        Require(equal.ChangeText(WeightUnit.Pounds) == "0 lb" && equal.PercentageText == "0%", "Normalize small changes that round to zero.");
        Require(WeightComparison.Nearest([first, middle, last], day.DayNumber - 1.2) == 1
            && WeightComparison.Nearest([first, last], day.DayNumber - 6) == 0
            && WeightComparison.Nearest([first, last], day.DayNumber + 1) == 1
            && WeightComparison.Nearest([], 0) == -1, "Snap to real weigh-ins and clamp beyond either end.");
        Console.WriteLine("Android weight selection, change and zero goal progress passed.");
    }
}
