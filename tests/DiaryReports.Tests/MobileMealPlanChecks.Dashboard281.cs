using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckDashboard281(string folder, DateOnly day)
    {
        var db = new DiaryStore(Path.Combine(folder, "dashboard281.sqlite"));
        var old = new DashboardSettings { Order = Enum.GetValues<DashboardShortcut>() };
        db.SaveDashboardSettings(old);
        Require(db.ReadDashboardSettings().Visible(296).First() == DashboardShortcut.Barcode,
            "Move scan to the left on upgrade for the previous default arrangement.");
        db.SaveDashboardSettings(old with { ShortcutsCustomized = true });
        Require(db.ReadDashboardSettings().Order.SequenceEqual(old.Order), "Do not migrate a deliberately restored order.");
        db.SaveDashboardSettings(new() { ShowHealthSummary = false });
        Require(!db.ReadDashboardSettings().ShowHealthSummary, "Remember direct navigation to the full Health screen.");
        db.SaveDashboardSettings(new());
        Require(db.ReadDashboardSettings().ShowHealthSummary && db.ReadDashboardSettings().ShowWaterByCalories,
            "Open the summary first and put water beside calories by default.");
        db.SaveTargetEdits(default, new DiaryTargets(2000, null, null, null));
        db.SaveWaterGoal(2000);
        var noon = new TimeOnly(12, 0);
        var first = db.StepWater(day, true, noon, db.ReadWaterDay(day))!;
        Require(first.Delta == 250 && first.After.GoalRatio == .125 && first.After.Percentage == "12%" &&
            db.StepWater(day, true, noon, first.Before) is null, "Use the water preset once and reject stale changes.");
        db.SaveWater(new WaterEntry(0, day, 100, 760));
        Require(!db.UndoWaterStep(first), "A later edit blocks undo.");
        var reduction = db.StepWater(day, false, noon, db.ReadWaterDay(day))!;
        Require(reduction.After.Entries is [{ Millilitres: 100, MinuteAdded: 720 }] && db.UndoWaterStep(reduction)
            && db.ReadWaterDay(day).Entries.SequenceEqual(reduction.Before.Entries),
            "Minus works across portions. Undo restores the original amounts, IDs and times.");
        var other = day.AddDays(-1);
        db.SaveWater(new WaterEntry(0, other, 30, 100));
        var small = db.StepWater(other, false, noon, db.ReadWaterDay(other))!;
        Require(small.Delta == -30 && small.After.Millilitres == 0 && db.StepWater(other, false, noon, small.After) is null
            && db.ReadWaterDay(day).Millilitres == 350 && db.UndoWaterStep(small), "Never go below zero or change another date.");
        db.SaveWaterUnit(WaterUnit.FluidOunces);
        var ounces = db.StepWater(day, true, noon, db.ReadWaterDay(day))!;
        Require(ounces.Delta == 237 && db.UndoWaterStep(ounces) && db.ReadWaterDay(day).Millilitres == 350,
            "Use the same 8 fl oz step as the water log.");
        var waterLog = db.ReadWaterDay(day);
        var custom = db.StepWater(day, true, noon, waterLog, 321)!;
        Require(custom.Delta == 321 && custom.After.Entries[^1].Millilitres == 321 &&
            db.UndoWaterStep(custom) && !db.UndoWaterStep(custom) &&
            db.ReadWaterDay(day).Entries.SequenceEqual(waterLog.Entries),
            "Undo a custom water log once, preserving the exact amount and earlier entries in ounce mode.");
        var large = db.StepWater(day, true, noon, waterLog, 473)!;
        Require(large.Delta == 473 && db.StepWater(day, true, noon, waterLog, 321) is null &&
            db.UndoWaterStep(large), "A stale custom amount cannot overwrite a newer preset.");
        Require(new WaterDay([], null).GoalRatio is null &&
            new WaterDay([new(1, day, 680, 720)], 2000) is { Percentage: "34%", GoalRatio: .34 } &&
            new WaterDay([new(1, day, 1200, 720)], 2000) is { Percentage: "60%", GoalRatio: .60 } &&
            new WaterDay([new(1, day, 2000, 720)], 2000).Percentage == "100%" &&
            new WaterDay([new(1, day, 2500, 720)], 2000).Percentage == "125%", "Retain actual amounts over the goal.");

        DiaryEntry Food(double? calories) => new(0, day, "Breakfast", "Oats", 100, null, new Nutrition(calories, 4, 16, 3));
        DashboardEnergy Meter(params DiaryEntry[] entries) =>
            DashboardEnergy.From(DiaryDaySummary.Create(entries, new DiaryTargets(2000, null, null, null)).Calories);
        Require(Meter(Food(1599)).State == EnergyState.Normal &&
            Meter(Food(1600)) is { State: EnergyState.Near, Balance: 400, Fraction: .8 } &&
            Meter(Food(2000)) is { State: EnergyState.Near, Balance: 0 } &&
            Meter(Food(2001)) is { State: EnergyState.Over, Balance: -1, Fraction: 1 } &&
            Meter(Food(1100), Food(null)) is { State: EnergyState.Unknown, Balance: null } &&
            DashboardEnergy.From(DiaryDaySummary.Create([Food(250)], default).Calories).Balance is null,
            "Distinguish under 80%, near, exact, over, partial, and no target.");
        db.Save(Food(1500));
        db.AppendMealDrafts([Food(600)]);
        var overview = db.ReadDailyOverview(day, day);
        Require(DashboardEnergy.From(overview.Food.Calories).State == EnergyState.Normal &&
            DashboardEnergy.From(overview.Projection!.Calories).State == EnergyState.Over,
            "Preview changes the gauge without logging dinner.");
        Console.WriteLine("Android 0.7.281 dashboard, calorie arc, hydration and undo passed.");
    }
}
