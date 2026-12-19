using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using M = CalorieContext.Mobile.InsightMetric;

internal static class MobilePersonalInsightChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Personal insights. " + message);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("cc-insights-");
        try
        {
            var store = new DiaryStore(Path.Combine(dir.FullName, "insights.db"));
            var day = new DateOnly(2026, 12, 12);
            var connected = new Dictionary<(DateOnly, M), InsightValue>();
            for (var i = 0; i < 7; i++)
            {
                var d = day.AddDays(i);
                store.Save(new DiaryEntry(0, d.AddDays(-1), "Dinner", "Test", 100, null, new(100 + i, i, 6, 1)));
                Check(store.TrySaveBiometric(null, new(0, BioMetric.Sleep, d, 480, 5 + i, "h")), "Sleep");
                connected[(d, M.Steps)] = new(i * 1000, "Example");
            }
            store.SaveWeight(new(day, 154, WeightUnit.Pounds));
            store.SaveWeight(new(day.AddDays(1), 70, WeightUnit.Kilograms));
            store.SaveActivity(new(0, day, "Walk", 20));
            store.Save(new DiaryEntry(0, day, "Lunch", "Unknown", 100, null, new(null, 1, 1, 1)));
            store.Save(new DiaryEntry(0, day, "Lunch", "Draft", 100, null, new(450, 70, 20, 30)), EntryDestination.Draft);
            connected[(day, M.Sleep)] = new(9, "Device");
            connected[(day, M.Weight)] = new(350, "Device");
            Check(store.TrySaveBiometric(null, new(0, BioMetric.HeartRate, day, 110, 64, "bpm", Context: "Resting"))
                && store.TrySaveBiometric(null, new(0, BioMetric.HeartRate, day, 220, 105, "bpm", Context: "Active")), "Pulse");
            var history = store.ReadInsightWindow(day.AddDays(6), 7);
            var matched = history.Compare(M.Sleep, M.Calories, connected);
            Check(matched.PriorFood && matched.Pairs.Length == 6 && matched.Pairs[0].Second.Number == 100 &&
                matched.Pairs[1].Day == day.AddDays(2) && matched.Pairs[0].First.Number == 5, "Wake day, prior food, incomplete data and precedence");
            var movement = (history with { Goals = new(new(SleepMinutes: 420), []) }).Compare(M.Sleep, M.Steps, connected);
            Check(movement.Pairs.Length == 7 && movement.Pairs[0].Second.Number == 0 &&
                movement.Observation().Contains("5 days") && movement.Observation().Contains("2 days"), "Paired sleep goal groups and recorded zero");
            Check(history.Compare(M.Weight, M.Protein, connected).Pairs is [{ First.Number: > 69 and < 71, Second.Number: 2 }, { First.Number: 70 }],
                "Weight conversion, device precedence and no draft foods");
            var resting = history.Compare(M.RestingPulse, M.WorkoutMinutes, connected);
            Check(resting.Pairs is [{ First.Number: 64, Second.Number: 20 }] && resting.Observation().Contains("two matching"), "Resting filter and sparse coverage");
            connected.Clear();
            Check(history.Compare(M.Sleep, M.Steps, connected).Pairs.Length == 0, "No synthetic steps");
            Console.WriteLine("Android personal insights passed for paired dates, sleep, local priority, units, zeroes, partial foods and sparse coverage.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }
}
