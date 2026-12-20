using CalorieContext.Mobile;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

internal static class MobileTrainingChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Training report · " + reason);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-training-");
        try { Verify(folder.FullName); }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }

    private static void Verify(string root)
    {
        var end = new DateOnly(2028, 3, 2);
        DateOnly Day(int n) => end.AddDays(-n);
        var today = Day(4);
        var path = Path.Combine(root, "exercise.db");
        var store = new DiaryStore(path) { PlanDay = () => today };
        var blank = store.ReadTraining(end, 30).Report;
        Check(blank.Current().Nutrition().All(p => p.Workout == default && p.Rest == default), "empty values");
        Check(blank.Previous()!.Days.Length == 30 && blank.Weeks().Select(w => w.Days.Length).SequenceEqual([7,7,7,7,2]),
            "aligned periods and partial week");
        Check(TrainingReport.Earliest(DateOnly.MinValue, 7) == DateOnly.MinValue, "safe lower bound");
        try { store.ReadTraining(end, 365); throw new Exception("Unbounded read"); }
        catch (ArgumentOutOfRangeException) { }

        store.SaveTargetEdits(default, new(2200, 135, 225, 70));
        store.SaveActivityGoals(new(Allowance: new(100, 150)));
        var initial = store.ReadActivityHistory();
        today = Day(2);
        store.SaveActivityGoals(new());
        today = end;
        store.SaveActivityGoals(new(Allowance: new(200, 180)));
        store.SaveActivityGoals(new(Allowance: new(210, 180)));
        try { store.SaveActivityGoals(new(), today, initial); throw new Exception("Missed concurrent edits"); }
        catch (InvalidOperationException) { }

        void Log(int i, double kcal, double? protein, EntryDestination to = EntryDestination.Diary) =>
            store.Save(new DiaryEntry(0, Day(i), "Lunch", "Sample meal", 100, null, new Nutrition(kcal, protein, 40, 10)), to);
        Log(0, 600, 30);
        Log(0, 999, 120, EntryDestination.Draft);
        Log(1, 100, 10);
        Log(1, 200, null);
        Log(2, 0, 0);
        Log(3, 1000, 50);
        Log(7, 2400, 90);
        store.SaveWater(new(0, Day(0), 500, 540));
        store.SaveWater(new(0, Day(4), 250, 480));
        store.SaveActivity(new ActivityCheckIn(0, Day(0), "Running", 30) { Energy = new(200, "unspecified") });
        store.SaveActivity(new(0, Day(0), "Walk", 10));
        store.SaveActivity(new(0, Day(1), "Running", 15));
        store.SaveActivity(new(0, Day(3), "Cycling", 40));
        var link = store.ReadWorkoutHistory(end, end).Entries.Single(e => e.Name == "Running").Activity;
        var stamp = HealthDay.For(end, TimeZoneInfo.Utc).Start.AddHours(8);
        var source = new HealthSource("sample.app", "Example");
        var run = new ConnectedWorkout("test", source, "Running", stamp, stamp.AddMinutes(30));
        Check(store.TryImportWorkout(end, run, null, TimeZoneInfo.Utc, stamp.AddHours(2),
            new("Example", "Running", 5000, 300, 132), link), "link watch workout");

        var snapshot = store.ReadTraining(end, 7);
        var period = snapshot.Report.Current();
        var meals = period.Nutrition();
        Check(period.WorkoutDays.Length == 3 && period.Sessions.Length == 4 && period.RestDays.Length == 4 &&
            period.Minutes == 95 && period.HeartRate == new TrainingStat(132, 1) &&
            period.Energy == new TrainingStat(300, 1) && period.Rate == new TrainingStat(10, 1),
            "one linked workout, one energy value, only measured minutes");
        Check(meals[0].Workout == new TrainingStat(1900d / 3, 3) && meals[0].Rest == new TrainingStat(0, 1)
            && meals[1].Workout == new TrainingStat(40, 2) && meals[1].Rest == new TrainingStat(0, 1) &&
            meals[4].Rest == new TrainingStat(250, 1) && meals[4].Workout == new TrainingStat(500, 1),
            "skip partially logged nutrients, count zeros and water independently");
        var filtered = snapshot.Report.Current("running");
        Check(filtered.MixedDays == 1 && filtered.Sessions.Length == 2 && filtered.OmittedDays == 1 &&
            filtered.RestDays.Length == 4 && filtered.Nutrition()[0].Workout == new TrainingStat(450, 2) &&
            snapshot.Report.Previous()!.Nutrition()[0].Rest == new TrainingStat(2400, 1), "filter and previous window");
        var time = TrainingReadings.Measures.Single(m => m.Metric == HealthMeasure.Sleep);
        var energy = TrainingReadings.Measures.Single(m => m.Metric == HealthMeasure.ActiveEnergy);
        var watch = new TrainingReadings();
        var active = new HealthRead(energy, HealthReadState.Available, new(350_700, [source]));
        watch.Add(Day(0), [active, new(time, HealthReadState.Available, new(28_800_000, [source]))]);
        watch.Add(Day(1), [new(time, HealthReadState.NoPermission)]);
        watch.Add(Day(2), [new(time, HealthReadState.Available, new(25_200_000, [source]))]);
        watch.Add(Day(3), [new(time, HealthReadState.Failed)]);
        Check(watch.Compare(period)[0] is { Workout: { Value: 8, Count: 1 }, Rest: { Value: 7, Count: 1 } }
            && watch.Compare(period)[2].Workout == new TrainingStat(350.7, 1), "sleep and activity units and missing reads");
        var sources = new HealthSources([new(source, [energy, time]), new(new("other.app", source.Name), [time])], false);
        Check(sources.Supported(source.Id, m => m != time).SequenceEqual([HealthMeasure.ActiveEnergy]) &&
            sources.Supported("missing.app", _ => true).Length == 0, "only available and permitted source types");
        Check(snapshot.Goals.Allowances.Length == 3 &&
            snapshot.Adjustment(Day(6), end, active) == "No dated rule" &&
            snapshot.Adjustment(Day(4), end, active).StartsWith("+150 ") &&
            snapshot.Adjustment(Day(2), end, active) == "Off" &&
            snapshot.Adjustment(end, end, active).StartsWith("+140 ") &&
            snapshot.Goals.On(Day(4)).Allowance!.Extra(active, Day(4), end) == null &&
            snapshot.Adjustment(end, end, null).Contains("unavailable"), "dated allowance changes and today-only target");

        using (var bytes = new MemoryStream())
        {
            store.StageVerifiedBackup(bytes, root, DateTimeOffset.Now);
            using var prepared = DiaryStore.PrepareAndroidBackup(bytes, root);
            var restored = new DiaryStore(Path.Combine(root, "restored.db")) { PlanDay = () => end };
            restored.RestoreAndroidBackup(prepared, root, null);
            var other = restored.ReadTraining(end, 7);
            Check(other.Goals.Allowances.SequenceEqual(snapshot.Goals.Allowances) &&
                other.Report.Current().Nutrition().SequenceEqual(meals) &&
                other.Report.Current().Sessions.SequenceEqual(period.Sessions), "full backup restores local training data");
        }
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++)
            Check(store.ReadTraining(end, 30).Report.Days.Length == 60, "bounded history");
        Console.WriteLine($"v0.7.251–260 workout, nutrition, hydration, watch sources, estimates and restore passed. 20 reads in {timer.ElapsedMilliseconds} ms.");

        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """INSERT INTO settings(key,value) VALUES('allowance_goal_2028-03-03','{"Steps":100}');""";
        cmd.ExecuteNonQuery();
        try { store.ReadActivityHistory(); throw new Exception("Invalid allowance row accepted"); }
        catch (InvalidDataException) { }
    }
}
