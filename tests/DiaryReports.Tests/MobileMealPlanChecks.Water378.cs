using CalorieContext.Core;
using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckCompactWater(string folder, DateOnly day)
    {
        var path = Path.Combine(folder, "water378.sqlite");
        var store = new DiaryStore(path) { PlanDay = () => day };
        var noon = new TimeOnly(12, 0);
        var empty = store.ReadWaterDay(day);
        Require(empty.PercentageFor(375) == "" && empty.QuickStep(false, 375) == 0 &&
            empty.CanAdjust(true, 375) && !empty.CanAdjust(false, 1) &&
            store.StepWater(day.AddDays(-1), true, noon, empty, 375) is null,
            "An empty log can be edited without a goal and stays tied to the reviewed date.");
        foreach (var unit in Enum.GetValues<WaterUnit>())
        {
            var model = empty with { Unit = unit };
            int standard = unit is WaterUnit.Cups or WaterUnit.FluidOunces ? 237 : 250;
            Require(model.QuickStep(true) == standard && model.QuickStep(true, 0) == standard &&
                model.QuickStep(true, 10000) == standard && model.QuickStep(true, 375) == 375,
                "Use a valid custom step in mL or the default for the selected unit.");
        }

        var first = store.StepWater(day, true, noon, empty, 375)!;
        store.SaveWaterGoal(2000);
        var water = store.ReadDailyOverview(day, day).Water;
        Require(!store.UndoWaterStep(first) && store.StepWater(day, false, noon, first.After, 100) is null &&
            water.Millilitres == 375 && water.Percentage == "18%" && water.PercentageFor(1) == "<1%" &&
            water.PercentageFor(0) == "0%" && water.PercentageFor(1200) == "60%" &&
            water.PercentageFor(1999) == "99%" && water.PercentageFor(2250) == "112%",
            "Setting a goal keeps the log, invalidates stale previews and shows the actual percentage above goal.");
        foreach (int invalid in new[] { -1, 0, 10000 })
            Require(!water.CanAdjust(true, invalid) && !water.CanAdjust(false, invalid) &&
                store.StepWater(day, true, noon, water, invalid) is null &&
                store.StepWater(day, false, noon, water, invalid) is null, "Reject invalid exact amounts.");
        Require(!water.CanAdjust(false, 376) && store.StepWater(day, false, noon, water, 376) is null &&
            water.QuickStep(false, 500) == 375 && water.QuickStep(false, 125) == 125,
            "An exact overdraw is rejected while quick minus can stop at zero.");
        var zero = store.StepWater(day, false, noon, water, water.QuickStep(false, 500))!;
        Require(zero.After.Millilitres == 0 && store.UndoWaterStep(zero) && !store.UndoWaterStep(zero),
            "Quick minus can clear the day and undo restores it once.");

        store.SaveWaterUnit(WaterUnit.FluidOunces);
        Require(store.StepWater(day, false, noon, water, 100) is null, "Reject a stale display unit.");
        var imperial = store.ReadWaterDay(day);
        Require(imperial.Unit.TryRead("8", WaterEntry.MaxMillilitres, out var ml) && ml == 237,
            "Convert the typed amount to whole mL once.");
        var added = store.StepWater(day, true, new(14, 10), imperial, (int)ml)!;
        var removed = store.StepWater(day, false, noon, added.After, 300)!;
        Require(removed.Delta == -300 && removed.After.Entries is [{ Millilitres: 312, MinuteAdded: 720 }] &&
            store.StepWater(day, false, noon, added.After, 300) is null &&
            store.UndoWaterStep(removed) && store.ReadWaterDay(day).Matches(added.After),
            "Exact minus uses newest drinks first. A repeated save fails and Undo preserves IDs and timestamps.");

        RunSql(path, FormattableString.Invariant(
            $"INSERT OR REPLACE INTO water_daily_totals(day, millilitres) VALUES ('{day:yyyy-MM-dd}', 500);"));
        var imported = store.ReadWaterDay(day);
        var across = store.StepWater(day, false, noon, imported, 700)!;
        Require(across.After.Entries is [{ IsDailyTotal: true, Millilitres: 412 }] &&
            store.UndoWaterStep(across) && store.ReadWaterDay(day).Matches(imported),
            "Reduce an imported Windows total last and restore it together with the timestamped drinks.");
        var almostFull = new WaterDay([new(0, day, WaterDiaryTransfer.MaxMillilitres - 1, null)], null);
        Require(almostFull.CanAdjust(true, 1) && !almostFull.CanAdjust(true, 2) &&
            almostFull.QuickStep(false, 500) == 500, "Respect the shared total limit with 64-bit amounts.");
        Console.WriteLine("Android 0.7.378 compact water, exact corrections, preview, stale edits and undo passed.");
    }
}
