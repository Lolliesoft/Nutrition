using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileActivityCaloriesChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Activity calories · " + reason);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-activity-calories-");
        try { Verify(folder.FullName); }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
        Console.WriteLine("Android activity estimates, reported calories, workout links, backup and export passed.");
    }

    private static void Verify(string folder)
    {
        var date = new DateOnly(2026, 12, 22);
        var store = new DiaryStore(Path.Combine(folder, "activity.db")) { PlanDay = () => date };
        var weight = new WeightCheckIn(date.AddDays(-1), 80, WeightUnit.Kilograms);
        store.SaveWeight(weight with { Day = date.AddDays(1), Amount = 90 });
        Check(store.ReadCheckInDay(date).EstimateWeight == null, "Do not use a future weigh-in.");
        store.SaveWeight(weight);
        Check(store.ReadCheckInDay(date) is { Weight: null, EstimateWeight: var prior } && prior == weight,
            "Use the previous weight as a suggestion only.");
        store.SaveWeight(weight with { Day = date, Amount = 79 });
        Check(store.ReadCheckInDay(date).EstimateWeight?.Amount == 79, "Today's check-in has priority.");

        var pace = ActivityCalories.Paces.Single(p => p.Code == "17190");
        var energy = ActivityCalories.Estimate(pace.Met, weight, 30)!;
        Check(energy is { Method: "met", Calories: 117.6, Met: 3.8 } &&
            energy == ActivityCalories.Estimate(pace.Met, new(date, weight.AmountIn(WeightUnit.Pounds), WeightUnit.Pounds), 30),
            "A 30 minute moderate walk at 80 kg excludes 42 kcal of resting energy. lb and kg agree.");
        Check(ActivityCalories.Estimate(8, weight, 0) == null && ActivityCalories.Estimate(8, weight, 1441) == null &&
            ActivityCalories.Estimate(8, weight with { Amount = double.NaN }, 30) == null &&
            ActivityCalories.Estimate(8, weight with { Amount = 1001 }, 30) == null, "Reject invalid inputs.");
        foreach (var p in ActivityCalories.Paces)
        {
            var estimate = ActivityCalories.Estimate(p.Met, weight, 30);
            Check(p.Name.Length <= ActivityCheckIn.MaxNameLength && p.Code.Length == 5 && estimate?.Calories > 0 &&
                ActivityCalories.SavedPace(new(0, date, p.Name, 30) { Energy = estimate }) == p,
                "Reopen exact pace and intensity for " + p.Name);
        }
        var initial = store.ReadDailyOverview(date, date).Food.Calories;
        store.SaveActivity(new(0, date, pace.Name, 30) { Energy = energy });
        var old = store.ReadCheckInDay(date).Workouts.Single();
        Check(old.Activity.Energy == energy && old.ActiveKcal == 117.6, "Persist calories, weight and MET.");
        var edited = old.Activity with { Minutes = 31, Energy = ActivityCalories.Estimate(pace.Met, weight, 31) };
        store.SaveActivity(edited, old);
        bool stale = false;
        try { store.SaveActivity(edited, old); }
        catch (InvalidOperationException) { stale = true; }
        Check(stale && store.ReadCheckInDay(date).Activities.Single() == edited, "Refuse stale edits.");
        store.SaveActivity(new(0, date, "Stretch", 10));
        store.SaveActivity(new(0, date, "Ice hockey", 45) { Energy = new(0, "manual-active") });
        store.SaveActivity(new(0, date, "Cycle", 30) { Energy = new(255, "manual-total") });
        store.SaveActivity(new(0, date, "Yoga", 30) { Energy = new(90, "unspecified") });
        var start = HealthDay.For(date, TimeZoneInfo.Utc).Start.AddHours(10);
        var source = new HealthSource("watch.example", "Watch");
        var workout = new ConnectedWorkout("morning", source, "Walking", start, start.AddMinutes(30));
        WorkoutDetails details = new(source.Name, workout.Name, 2410, 132, 106);
        Check(store.TryImportWorkout(date, workout, null, TimeZoneInfo.Utc, start.AddHours(1), details, edited),
            "Link the matching workout.");
        var checkIns = store.ReadCheckInDay(date);
        var walk = new ActivityCheckIn(0, date, "Walk", 30);
        var match = ActivityCalories.SimilarWatches(checkIns.Workouts, walk).Single();
        Check(checkIns.Workouts.Length == 5 && match?.Activity == edited && match.ActiveKcal == 132 &&
            match.CheckInCaption.Contains("Watch") && ActivityCalories.SimilarWatches(checkIns.Workouts, new(0, date, "Run", 30)).Length == 0,
            "Reuse one existing watch entry without losing the diary estimate.");
        Check(checkIns.Workouts.Single(w => w.Name == "Stretch").ActiveKcal == null &&
            checkIns.Workouts.Single(w => w.Name == "Ice hockey").ActiveKcal == 0 &&
            store.ReadTraining(date, 7).Report.Current().Energy == new TrainingStat(132, 2),
            "Keep measured zero distinct from missing, use the watch reading once and exclude gross and unknown calories.");
        Check(store.ReadDailyOverview(date, date).Food.Calories == initial, "Activity never adds food budget credit.");
        var transfer = store.ReadDiaryTransfer(date, date, includeDailyDetails: true);
        Check(transfer.Activities.Single(a => a.Value?.Name == pace.Name).Value?.Energy == edited.Energy &&
            transfer.Activities.Single(a => a.Value?.Name == "Cycle").Value?.Energy?.Method == "manual-total",
            "Transfer the original energy basis. Health Connect readings stay local.");
        using var backup = new MemoryStream();
        store.StageVerifiedBackup(backup, folder, DateTimeOffset.Now);
        using var preview = DiaryStore.PrepareAndroidBackup(backup, folder);
        var restored = new DiaryStore(Path.Combine(folder, "restored.db")) { PlanDay = () => date };
        restored.RestoreAndroidBackup(preview, folder, null);
        Check(restored.ReadCheckInDay(date).Workouts.SequenceEqual(checkIns.Workouts), "Restore every energy basis and watch detail.");
        var cycle = checkIns.Workouts.Single(w => w.Name == "Cycle");
        restored.SaveActivity(cycle.Activity with { Energy = null }, cycle);
        Check(restored.ReadCheckInDay(date).Activities.Single(a => a.Name == "Cycle").Energy == null,
            "Duration only clears any previously entered calories.");
        var original = checkIns.Workouts.Single(w => w.Key == workout.Key);
        restored.SaveActivity(edited with { Name = "Park loop", Minutes = 15 }, original);
        var renamed = restored.ReadCheckInDay(date).Workouts;
        Check(ActivityCalories.SimilarWatches(renamed, walk).Single().Key == original.Key &&
            ActivityCalories.SimilarWatches(renamed, walk with { Day = date.AddDays(-1) }).Length == 0,
            "Use recorded sport and elapsed time even if the check-in is renamed or shortened. Keep dates separate.");
        var evening = workout with { Id = "evening", Source = new("another.watch", "Another watch"),
            Start = start.AddHours(6), End = start.AddHours(6.5) };
        Check(restored.TryImportWorkout(date, evening, null, TimeZoneInfo.Utc, start.AddHours(7),
            details with { Source = evening.Source.Name }), "A second walk later on the same day can be recorded.");
        var both = restored.ReadCheckInDay(date).Workouts;
        var choices = ActivityCalories.SimilarWatches(both, walk);
        Check(choices.Length == 2 && choices[0].Key == evening.Key && choices[1].Key == original.Key,
            "Offer every similar saved recording, closest duration first.");
        stale = false;
        try { restored.SaveActivity(walk, reviewedWatches: ActivityCalories.SimilarWatches(renamed, walk)); }
        catch (InvalidOperationException) { stale = true; }
        Check(stale && restored.ReadCheckInDay(date).Workouts.Length == both.Length,
            "Recheck new watch matches in the transaction before saving a separate check-in.");
        restored.SaveActivity(walk, reviewedWatches: choices);
        Check(restored.ReadCheckInDay(date).Workouts.Length == both.Length + 1, "Allow an explicitly separate walk.");
    }
}
