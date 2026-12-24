using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckDashboardPreferences(string folder)
    {
        var path = Path.Combine(folder, "dashboard81.sqlite");
        var diary = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 15);
        var start = diary.ReadDailyOverview(day, day);
        var shortcuts = start.Dashboard with
        {
            WaterInShortcutRow = true,
            Order = [DashboardShortcut.Water, .. start.Dashboard.Order.Where(i => i != DashboardShortcut.Water)]
        };
        Require(shortcuts.Visible(296, 2).SequenceEqual([DashboardShortcut.Water])
            && shortcuts.Visible(296, 1).Length > 1
            && start.Dashboard.Visible(296, 2).SequenceEqual(start.Dashboard.Visible(296)),
            "A large-text water total has room in the shortcut row without reducing the compact drop's shortcuts.");
        foreach (var scale in new[] { 1d, 1.45, 2d })
        {
            double size = DashboardSettings.ActionTextSize(108, scale, 13, 5.1);
            double dock = DashboardSettings.ActionTextSize(71, scale, 12, 9 * .58);
            Require(size >= 13 && size <= 13 * scale && size * 5.1 <= 103 &&
                dock >= 12 && dock * 9 * .58 <= 66, "Keep full labels in narrow dashboard buttons.");
        }
        Require(DashboardSettings.ActionTextSize(210, 2, 13, 5.1) == 26 &&
            DiaryMetricLayout.Stack(274, 2) && DiaryMetricLayout.StackWater(274, 2),
            "Respect enlarged text on wide rows and stack narrow nutrient and water rows.");
        Console.WriteLine("Android 0.7.379 dashboard labels, large text and water shortcuts passed.");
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
        CheckCompactWater(folder, day);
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
        Require(diary.CopyYesterdayMeal(day, "Dinner", yesterday) == null
            && diary.CopyYesterdayMeal(day, "Lunch", [yesterday[0] with { Name = "Stale" }]) == null
            && diary.CopyYesterdayMeal(DateOnly.MinValue, "Lunch", yesterday) == null
            && diary.CopyYesterdayMeal(day, "Lunch", yesterday) != null, "Copy only the reviewed meal from the previous date.");
        var copied = diary.ReadDay(day).Single(f => f.Meal == "Lunch");
        dashboard = diary.ReadDailyOverview(day, day);
        Require(copied.Id != yesterday[0].Id && copied.Nutrition == soup.Nutrition && diary.ReadDay(day).Count == 2
            && dashboard.Food.ExtraNutrients[0].Logged.Subtotal == 430
            && dashboard.Projection!.ExtraNutrients[0].Logged.Subtotal == 645
            && dashboard.ConsumedReview!.Alerts.Count == 1 && dashboard.ProjectedReview!.Alerts.Count == 2,
            "Separate projected and logged alerts, retain nutrition and append to the day.");
        CheckDashboardRefreshAndUndo(diary, day, dashboard, yesterday, copied);
        Require(diary.ChangeLoggedFood(copied with { IsProblemFood = true }, LoggedFoodAction.Duplicate) != null
            && diary.ChangeLoggedFood(copied, LoggedFoodAction.Move, "Dinner") != null
            && diary.ChangeLoggedFood(copied, LoggedFoodAction.Delete) == null, "Reject changes to a stale meal entry.");
        var duplicate = diary.ReadDay(day).Single(f => f.Meal == "Lunch");
        Require(duplicate.Id != copied.Id && diary.ChangeLoggedFood(duplicate, LoggedFoodAction.Delete) != null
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

    private static void CheckDashboardRefreshAndUndo(DiaryStore diary, DateOnly day, DailyOverview overview,
        DiaryEntry[] yesterday, DiaryEntry copied)
    {
        var lunch = overview.Food.Meals.Single(m => m.Name == "Lunch");
        var same = diary.ReadDailyOverview(day, day).Food.Meals.Single(m => m.Name == "Lunch");
        Require(lunch.HasSameRows(same) && lunch[0].IsProblemFood &&
            !lunch.HasSameRows(new DiaryMeal("Lunch", [copied], []) { Draft = lunch.Draft }),
            "An unchanged meal is reusable after a refresh. A changed flag or nutrient selection is not.");
        diary.SaveDiaryNutrients([DiaryNutrient.Optional[3]]);
        Require(!lunch.HasSameRows(diary.ReadDailyOverview(day, day).Food.Meals.Single(m => m.Name == "Lunch")),
            "Refresh daily nutrient contributions even when the logged rows stay the same.");
        diary.SaveDiaryNutrients([DiaryNutrient.Optional[0], DiaryNutrient.Optional[3]]);
        var before = diary.ReadDay(day);
        Require(diary.CopyYesterdayMeal(day, "Lunch", yesterday) is { } copy && diary.UndoBatch(copy) &&
            diary.ReadDay(day).SequenceEqual(before), "Undo yesterday's copy without removing a matching existing food.");
        Require(diary.ChangeLoggedFood(lunch[0], LoggedFoodAction.Move, "Breakfast") is { } move && diary.UndoBatch(move) &&
            diary.ReadDay(day).SequenceEqual(before), "An undo after moving a flagged food preserves identity.");
        Require(diary.ChangeLoggedFood(lunch[0], LoggedFoodAction.Delete) is { } deleted && diary.UndoBatch(deleted) &&
            !diary.UndoBatch(deleted) && diary.ReadDay(day).SequenceEqual(before), "Undo a single deletion only once.");
        var duplicate = diary.ChangeLoggedFood(lunch[0], LoggedFoodAction.Duplicate)!;
        var changed = duplicate.After.Single().Food with { Name = "Already edited" };
        diary.Save(changed);
        Require(!diary.UndoBatch(duplicate) && diary.ReadDay(day).Contains(changed),
            "Undo must preserve a subsequently edited duplicate.");
        Require(diary.ChangeLoggedFood(changed, LoggedFoodAction.Delete) != null && diary.ReadDay(day).SequenceEqual(before),
            "The remaining foods and draft are still available.");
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
