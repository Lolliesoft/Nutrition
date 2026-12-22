using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileFitnessChecks
{
    private static readonly DateOnly Day = new(2026, 12, 16);
    private static readonly HealthSource Watch = new("demo.watch", "Watch");
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Start = HealthDay.For(Day, Zone).Start;
    private static readonly DateTimeOffset Now = Start.AddHours(17);

    private static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException($"Fitness · {description}");
    }

    internal static async Task RunAsync()
    {
        await VitalsAsync();
        Sleep();
        var folder = Directory.CreateTempSubdirectory("cc-fitness-");
        try { Workouts(folder.FullName); WorkoutOverlapReview(folder.FullName); }
        finally { SqliteConnection.ClearAllPools(); folder.Delete(true); }
        Console.WriteLine("Android fitness passed for workout selection, atomic imports, trends, weekly goals, restore, vitals and sleep.");
    }

    private static void Workouts(string path)
    {
        var db = new DiaryStore(Path.Combine(path, "log.db"));
        var run = new ConnectedWorkout("run", Watch, "Running", Start.AddHours(6), Start.AddHours(7));
        var twin = run with { Source = new("twin", Watch.Name), Start = run.Start.AddMinutes(12), End = run.End.AddMinutes(12) };
        var walk = new ConnectedWorkout("walk", Watch, "Walking", Start.AddHours(-4), Start.AddHours(-3.5));
        var old = run with { Id = "older", Start = run.Start.AddDays(-8), End = run.End.AddDays(-8) };
        var batch = new WorkoutBatch([run, twin, walk, run, old, run with { Id = "future", End = Now.AddHours(1) }], false);
        var all = batch.Completed(WorkoutReview.Window(Day, 7, Day, Zone), Now, null);
        Check(all.Length == 3 && batch.Completed(WorkoutReview.Window(Day, 14, Day, Zone), Now, Watch.Id).Length == 3 &&
            WorkoutReview.First(Day.AddDays(-9), 28, Day) == Day.AddDays(-27), "review windows, filter, pending and repeated ids");
        var review = WorkoutReview.Review(all, db, Zone);
        Check(WorkoutReview.DistinctNew(review).Count() == 2 && WorkoutReview.Overlap(run, twin), "overlap between two new workouts");
        Check(!WorkoutReview.Overlap(run, twin with { Start = twin.Start.AddSeconds(1), End = twin.End.AddSeconds(1) }),
            "sub-threshold overlap");
        WorkoutImport Item(ConnectedWorkout workout, double? metres = null) => new(workout,
            DateOnly.FromDateTime(workout.Start.UtcDateTime), new(workout.Source.Name, workout.Name, metres, 150, 127));
        void Fail(params WorkoutImport[] items)
        {
            try { db.ImportWorkouts(items, null, Zone, Now, default); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Batch should have been rejected.");
        }
        Fail(Item(run), Item(twin));
        Fail(Item(walk), Item(run) with { Day = Day.AddDays(-1) });
        Fail(Item(run), Item(walk) with { Details = new("wrong app", walk.Name, 10, 10, 10) });
        try { db.ImportWorkouts([Item(walk)], null, Zone, Now, new CancellationToken(true)); throw new Exception("Uncancelled save"); }
        catch (OperationCanceledException) { }
        Check(db.ReadWorkoutHistory(Day.AddDays(-10), Day).Entries.Length == 0, "failed batches roll back");
        db.SaveActivity(new(0, Day, "Park run", 58));
        Check(!WorkoutReview.Review([run], db, Zone).Single().BulkEligible, "manual check-in requires review");
        Fail(Item(walk), Item(run));
        var link = db.ReadWorkoutHistory(Day, Day).Entries.Single().Activity;
        db.DeleteActivity(link);
        db.ImportWorkouts([Item(walk), Item(run, 7500), Item(old, 5000)], Watch.Id, Zone, Now, default);
        Fail(Item(run));
        Check(!WorkoutReview.DistinctNew(WorkoutReview.Review(all, db, Zone)).Any(), "no repeat imports after save");

        Check(WeeklyWorkoutGoals.TryRead("150", "4", "15.5", out var goals, out _) && goals == new WeeklyWorkoutGoals(150, 4, 15.5)
            && !WeeklyWorkoutGoals.TryRead("0", "", "", out _, out _)
            && !WeeklyWorkoutGoals.TryRead("", "-1", "NaN", out _, out _)
            && WeeklyWorkoutGoals.TryRead("", null, " ", out var none, out _) && none == null, "optional weekly goals");
        db.SaveActivityGoals(new(6000, 4, 200, 420, new(100, 200), goals));
        var week = db.ReadWorkoutHistory(Day.AddDays(-6), Day);
        var progress = goals!.Progress(week).ToArray();
        Check(progress.Select(p => p.Amount).SequenceEqual(new double[] { 90, 2, 7.5 }) && progress[0].Fraction == 0.6,
            "weekly minutes, count and running distance");
        var history = db.ReadWorkoutHistory(DateOnly.MinValue, Day);
        var insights = WorkoutInsights.Create(history, Day, 28, WorkoutMeasure.Minutes);
        Check(insights.Readings.Length == 28 && insights.Readings[^1].Value == 60 && insights.Readings[^2].Value == 30 &&
            insights.Comparison.Contains("50% more") && insights.BestDuration.Contains("Running") && insights.BestDistance.Contains("Running"),
            "selected days, previous seven and personal bests");
        var distance = WorkoutInsights.Create(history, Day, 7, WorkoutMeasure.Distance);
        Check(distance.Readings.Length == 6 && distance.Readings[^1].Value == 7.5 && distance.Total.Contains("partial") &&
            !distance.Comparison.Contains("%"), "unknown distance does not become a measured zero");
        db.SaveActivity(new(0, Day.AddDays(-3), "Jog", 12));
        Check(goals.Progress(db.ReadWorkoutHistory(Day.AddDays(-6), Day)).Last().Missing == 1, "missing run is flagged");
        Check(WorkoutInsights.Create(history, Day, 7, WorkoutMeasure.Sessions, "Walking").Readings.Sum(r => r.Value) == 1, "type filter");
        using var data = new MemoryStream();
        db.ExportBackup(data, path, Now);
        data.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(data, path);
        var restored = new DiaryStore(Path.Combine(path, "restored.db"));
        restored.RestoreAndroidBackup(prepared, path, null);
        Check(restored.ReadActivityGoals() == db.ReadActivityGoals() &&
            !WorkoutReview.DistinctNew(WorkoutReview.Review(all, restored, Zone)).Any(), "weekly goals and duplicate checks after restore");
    }

    private static void WorkoutOverlapReview(string path)
    {
        var db = new DiaryStore(Path.Combine(path, "overlap.db"));
        var start = Start.AddMinutes(-10);
        var run = new ConnectedWorkout("first", new("garmin.test", "Garmin Connect"), "Running", start, start.AddMinutes(60));
        var mirror = new ConnectedWorkout("copy", new("samsung.test", "Samsung Health"), "Running",
            start.AddMinutes(12), start.AddMinutes(72));
        var partial = mirror with { Id = "later", Start = start.AddMinutes(24), End = start.AddMinutes(84) };
        var warmup = run with { Id = "warmup", End = start.AddMinutes(10) };
        var choices = WorkoutReview.Review([run, partial, warmup], db, Zone);
        Check(choices[0].Peer == partial && choices[1].Peer == run && choices[2].Peer == null &&
            WorkoutReview.DistinctNew(choices).Select(c => c.Workout).SequenceEqual([run, warmup]),
            "A short warm-up stays separate, but select new picks a single recording when two apps overlap by 60%.");
        Check(WorkoutReview.Compare(run.Start, run.End, mirror) == WorkoutOverlap.Duplicate &&
            WorkoutReview.Compare(run.Start, run.End, partial) == WorkoutOverlap.Review &&
            WorkoutReview.Compare(run.Start, run.End, partial with { Start = partial.Start.AddMilliseconds(1),
                End = partial.End.AddMilliseconds(1) }) == WorkoutOverlap.None, "Exact overlap boundaries.");
        WorkoutImport Item(ConnectedWorkout w) => new(w, DateOnly.FromDateTime(w.Start.UtcDateTime),
            new(w.Source.Name, w.Name, 5000, 150, 127));
        var rejected = false;
        try { db.ImportWorkouts([Item(run), Item(partial)], null, Zone, Now, default); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected && db.ReadWorkoutHistory(Day.AddDays(-1), Day).Entries.Length == 0,
            "Near matches from two apps cannot be imported together. The batch rolls back.");
        db.ImportWorkouts([Item(run)], run.Source.Id, Zone, Now, default);
        var review = WorkoutReview.Review([mirror, partial], db, Zone);
        Check(review[0].Saved && review[0].Existing?.Source == run.Source.Name &&
            !review[1].Saved && !review[1].BulkEligible && review[1].Existing?.Overlap == WorkoutOverlap.Review &&
            db.SavedWorkouts([run, mirror, partial]).SetEquals([run.Key, mirror.Key]),
            "Find existing recordings across midnight and across source filters without marking partial matches as saved.");
        bool Save(ConnectedWorkout w, WorkoutChoice? reviewed) =>
            db.TryImportWorkout(Day, w, w.Source.Id, Zone, Now, Item(w).Details, reviewed: reviewed);
        Check(!Save(mirror, review[0]) && !Save(partial, null) && !Save(partial, choices[1]) &&
            Save(partial, review[1]) && !Save(partial, review[1]) &&
            db.ReadWorkoutHistory(Day.AddDays(-1), Day).Entries.Length == 2,
            "Only an explicitly reviewed partial match may be saved separately, once.");
        var elliptical = ActivityCalories.Paces.First(p => p.Sport == "Elliptical");
        var estimate = new ActivityCheckIn(0, Day, elliptical.Name, 30)
            { Energy = ActivityCalories.Estimate(elliptical.Met, new(Day, 70, WeightUnit.Kilograms), 30) };
        Check(WorkoutHistory.Similar(estimate, "Elliptical", 31) &&
            WorkoutHistory.Similar(estimate, "Workout", 30) && !WorkoutHistory.Similar(estimate, "Workout", 34) &&
            !WorkoutHistory.Similar(estimate, "Rowing", 30) &&
            !WorkoutHistory.SameSport(new(0, Day, "Field hockey", 60), "Ice hockey"),
            "Review estimates with recognized watch sports and very close unclassified sessions, not unrelated sports.");
    }

    private static async Task VitalsAsync()
    {
        var window = HealthDay.For(Day, Zone);
        var vitals = HealthMeasureInfo.Vitals;
        Check(vitals.Length == 3 && HealthMeasureInfo.Base.Length == 7 && !HealthMeasureInfo.Base.Intersect(vitals).Any(),
            "new vitals separate from standard access");
        var results = await HealthConnectSummary.ReadAsync(window, Watch.Id, _ => true,
            (m, _, _, _) => Task.FromResult<HealthValue?>(m switch
            {
                HealthMeasure.BloodPressure => new(118, [Watch], Now, 72),
                HealthMeasure.BloodGlucose => new(5, [Watch], Now),
                HealthMeasure.RestingHeartRate => new(58, [Watch], Now),
                _ => throw new Exception("Unexpected request")
            }), default, vitals);
        Check(results.All(r => r.State == HealthReadState.Available) &&
            results.Select(r => r.Value!.Format(r.Info.Metric, WeightUnit.Pounds)).Order().SequenceEqual(
                new[] { "118/72 mmHg", "5 mmol/L", "58 bpm" }.Order()), "paired pressure and native vital units");
        var invalid = await HealthConnectSummary.ReadAsync(window, Watch.Id, _ => true,
            (m, _, _, _) => Task.FromResult<HealthValue?>(m switch
            {
                HealthMeasure.BloodPressure => new(118, [Watch], Now),
                HealthMeasure.BloodGlucose => new(5, [Watch], window.End),
                _ => new(58, [new("other", Watch.Name)], Now)
            }), default, vitals);
        Check(invalid.All(r => r.State == HealthReadState.Failed && r.Value == null), "reject incomplete, wrong date and mixed source");
    }

    private static void Sleep()
    {
        var awake = SleepSession.AwakeTime(Start, Start.AddHours(6),
            [new(Start.AddMinutes(5), Start.AddMinutes(20)), new(Start.AddMinutes(-5), Start.AddMinutes(10)),
                new(Start.AddMinutes(350), Start.AddMinutes(370))]);
        Check(awake == TimeSpan.FromMinutes(30), "clipped awake stages without double subtraction");
        var today = new SleepSession(Watch, Start.AddMinutes(10), Start.AddHours(8).AddMinutes(10), awake);
        var prior = new SleepSession(Watch, Start.AddDays(-1).AddMinutes(-10), Start.AddDays(-1).AddHours(7), TimeSpan.Zero);
        var other = today with { Source = new("other", Watch.Name), End = Start.AddHours(11) };
        var report = SleepInsights.Create([today, prior, other, today with { Start = Start.AddHours(6) },
            today with { End = Now.AddHours(2) }, today with { End = Start }, prior with { Start = prior.Start.AddDays(-2), End = prior.End.AddDays(-2) }],
            Day.AddDays(-6), Day, Now, Zone, Watch.Id);
        Check(report.Nights.Length == 3 && report.Nights[^1].Day == Day && report.Nights[^1].Hours == 7.5 &&
            report.Nights[^1].ChartValue(1) == 1450 && report.Variation(n => n.BedMinute) == 20 &&
            report.Variation(n => n.WakeMinute) == 70, "wake day, midnight, consecutive nights only, source and main session");
        var one = SleepInsights.Create([today, other], Day, Day, Now, Zone, null);
        Check(one.Nights.Single().Session == other && one.Variation(n => n.WakeMinute) == null,
            "no duplicate sleep or fake consistency");
        var empty = SleepInsights.Create([], Day, Day, Now, Zone, null);
        Check(empty.AverageHours == null && empty.Variation(n => n.BedMinute) == null, "no readings");
        TrendDay Meal(int ago, int known, int kcal) => new(Day.AddDays(-ago), new(kcal, known, 1), default, default, default);
        var comparison = report.Compare([Meal(0, 1, 999), Meal(1, 1, 720), Meal(2, 0, 100)], ComparisonFood.Calories, new(new(), []));
        Check(comparison.Days.Length == 1 && comparison.Days[0].Date == Day.AddDays(-1) &&
            comparison.Days[0].Food == "720 kcal" && comparison.Days[0].Reading == "7 h 30 min", "prior food date and complete values only");
        var ny = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var spring = new DateOnly(2026, 3, 8);
        var jump = new SleepSession(Watch, new(2026, 3, 7, 23, 0, 0, TimeSpan.FromHours(-5)),
            new(2026, 3, 8, 7, 0, 0, TimeSpan.FromHours(-4)), TimeSpan.Zero);
        Check(SleepInsights.Create([jump], spring, spring, Now, ny, null).AverageHours == 7, "DST uses elapsed time");
    }
}
