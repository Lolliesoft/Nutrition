using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckWidgets380(string folder, DateOnly day)
    {
        var diary = new DiaryStore(Path.Combine(folder, "widgets380.sqlite")) { PlanDay = () => day };
        var daily = new WidgetInstance(4, HomeWidgetKind.Daily, 318, 148);
        var quick = new WidgetInstance(7, HomeWidgetKind.Quick, 218, 68);
        var options = new WidgetOptions { Totals = true, Carbs = false, DrinkMl = 375 };
        var day100 = new PremiumStatus(PremiumMode.Free, PremiumPlan.Monthly, TrialDay: 100);
        var day101 = day100 with { TrialDay = 101 };
        var active = day101 with { Mode = PremiumMode.Active };
        var water = diary.ReadWaterDay(day);
        var tap = new WidgetTap(9, day.DayNumber, (int)water.Unit, 375);
        Require(tap.CanEdit(9, day, water, quick, options, day100) &&
            !tap.CanEdit(9, day, water, quick, options, day101) &&
            tap.CanEdit(9, day, water, daily, options, active), "Widget edits respect the diary access boundary.");
        Require(!tap.CanEdit(10, day, water, daily, options, active) &&
            !tap.CanEdit(9, day.AddDays(1), water, daily, options, active) &&
            !tap.CanEdit(9, day, diary.ReadWaterDay(day.AddDays(1)), daily, options, active) &&
            !new WidgetTap(9, -1, -1, -1).CanEdit(9, day, water, daily, options, active) &&
            !tap.CanEdit(9, day, water with { Unit = WaterUnit.Litres }, daily, options, active) &&
            !tap.CanEdit(9, day, water, daily, options with { Water = false }, active) &&
            !tap.CanEdit(9, day, water, quick, options with { Actions = [WidgetAction.Scan] }, active) &&
            !tap.CanEdit(9, day, water, quick, options with { DrinkMl = 125 }, active),
            "Reject a stale revision, midnight, legacy intents and changed widget controls, amounts or units.");
        var added = diary.StepWater(day, true, new(8, 45), water, tap.AmountMl)!;
        var after = diary.ReadWaterDay(day);
        Require(WidgetTap.CanUndo(added, after, day100) && !WidgetTap.CanUndo(added, after, day101) &&
            !WidgetTap.CanUndo(added, after with { Unit = WaterUnit.Litres }, active) &&
            !WidgetTap.CanUndo(added, water, active) && diary.ReadHomeOverview(day).WaterSummary.Contains("No goal"),
            "Only offer an undo against the current water log and access.");
        diary.SaveWaterGoal(1500);
        var changed = diary.ReadHomeOverview(day);
        Require(!WidgetTap.CanUndo(added, changed.Water, active) && !diary.UndoWaterStep(added) &&
            changed.WaterSummary.Contains("25%"), "A changed goal invalidates Undo while keeping the drink.");

        diary.SaveTargetEdits(default, new(2000, 30, 250, 65));
        diary.Save(new DiaryEntry(0, day, "Lunch", "Example", 100, null, new(200, 10, 35, 2)));
        var logged = diary.ReadDay(day).Single();
        var home = diary.ReadHomeOverview(day);
        var summary = home.Summary(options, false);
        Require(summary.Contains("20 g left") && !summary.Contains("Carbs") &&
            !home.Summary(options, true).Contains("Protein") && home.Summary(options with { Totals = false }, false) == "",
            "Spoken widget targets and balances respect the visibility of each row and totals.");
        diary.Save(logged with { Grams = 400, Nutrition = new(800, 40, 140, 8) });
        var edited = diary.ReadHomeOverview(day);
        Require(edited.Food.Protein.OverTarget && edited.Summary(options, false).Contains("10 g over") &&
            edited.Energy.Balance == 1200 && edited.Water.Millilitres == 375,
            "Widgets pick up a saved entry correction and over-target status.");
        diary.Save(new DiaryEntry(0, day, "Snacks", "Missing protein", 30, null, new(50, null, 12, 0)));
        var partial = diary.ReadHomeOverview(day).Summary(options, false);
        Require(partial.Contains("1 of 2 foods with data") && !partial.Contains("10 g over"),
            "Partial macro totals must not announce a precise remaining amount.");
        Console.WriteLine("Android 0.7.380 widget revisions, water, access, edits and spoken summaries passed.");
    }
}
