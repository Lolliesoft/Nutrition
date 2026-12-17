using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileWorkoutHistoryChecks
{
    private static void Check(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException("Workout history · " + reason);
    }

    private sealed class TestProvider(ConnectedWorkout session) : IHealthDataProvider
    {
        public bool Available => true;
        public bool CanReadWorkouts { get; set; } = true;
        public string Name => "Health Connect";
        public string Privacy => "";
        public string UnavailableMessage => "";
        public bool Pulse { get; set; } = true;
        public bool Partial { get; set; }
        public int Reads { get; private set; }
        public bool Allowed(HealthMeasureInfo type) => type.Metric != HealthMeasure.HeartRate || Pulse;
        public Task RequestAsync() => throw new NotSupportedException();
        public Task RequestWorkoutsAsync() => throw new NotSupportedException();
        public bool Manage() => false;
        public HealthSource Resolve(string id) => session.Source;
        public Task<WorkoutBatch> ReadWorkoutsAsync(HealthDay day, CancellationToken token) => throw new NotSupportedException();
        public Task<HealthSourceBatch> FindSourcesAsync(HealthMeasure metric, HealthDay range, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<HealthValue?> ReadAsync(HealthMeasure metric, HealthDay window, string? id, CancellationToken token)
        {
            Check(window.Start == session.Start && window.End == session.End && id == session.Source.Id, "session scope");
            Reads++;
            if (Partial && metric == HealthMeasure.Distance) throw new IOException("Missing distance");
            var origin = Partial ? new HealthSource("other.app", session.Source.Name) : session.Source;
            var number = metric switch
            {
                HealthMeasure.Distance => 5000,
                HealthMeasure.ActiveEnergy => 320000,
                HealthMeasure.HeartRate => 138,
                _ => throw new InvalidOperationException()
            };
            return Task.FromResult<HealthValue?>(new HealthValue(number, [origin]));
        }
    }

    internal static async Task RunAsync()
    {
        var day = new DateOnly(2024, 2, 29);
        var week = new WorkoutPeriod(day, false);
        var month = new WorkoutPeriod(day, true);
        Check(week.Start == day.AddDays(-6) && week.End == day && week.Shift(-1).End == week.Start.AddDays(-1) &&
            month.Start == new DateOnly(2024, 2, 1) && month.End == day && month.Shift(1).Start == day.AddDays(1) &&
            new WorkoutPeriod(DateOnly.MinValue, true).Shift(-1).Start == DateOnly.MinValue &&
            new WorkoutPeriod(DateOnly.MaxValue, true).Shift(1).End == DateOnly.MaxValue, "period boundaries");

        var zone = TimeZoneInfo.Utc;
        var start = HealthDay.For(day, zone).Start.AddHours(8);
        var now = start.AddHours(10);
        var run = new ConnectedWorkout("test", new("sample.fit", "Sample Fitness"), "Running", start, start.AddMinutes(30));
        var provider = new TestProvider(run);
        var details = await WorkoutDetails.ReadAsync(run, provider, default);
        Check(details == new WorkoutDetails("Sample Fitness", "Running", 5000, 320, 138) &&
            details.Pace(run.Minutes) == "6:00 /km" && details.StillAllowed(provider), "elapsed pace and units");
        provider.Pulse = false;
        Check(!details.StillAllowed(provider), "changed permissions after preview");
        provider.Partial = true;
        var partial = await WorkoutDetails.ReadAsync(run, provider, default);
        Check(partial.Metres == null && partial.ActiveKcal == null && partial.AverageBpm == null &&
            partial.Pace(30) == "—" && provider.Reads == 5, "denied, failed and wrong-source measurements");
        Check(!(details with { ActiveKcal = double.NaN }).Valid && !(details with { Source = "bad\nname" }).Valid &&
            (details with { Metres = 0 }).Pace(30) == "—", "unusable values");
        var directory = Directory.CreateTempSubdirectory("workout-history-");
        try
        {
            var path = Path.Combine(directory.FullName, "workout.db");
            var db = new DiaryStore(path);
            db.SaveActivity(new(0, day, "Morning run", 29));
            db.SaveActivity(new(0, day, "Walk", 30));
            db.SaveActivity(new(0, day.AddDays(-8), "Cycling", 60));
            db.SaveActivity(new(0, day.AddDays(1), "Running", 30));
            var single = db.ReadWorkoutHistory(day, day);
            var link = single.PossibleMatches(run).Single();
            Check(link.Name == "Morning run" && !WorkoutHistory.Similar(link with { Minutes = 12 }, run), "match type and time");
            bool Save(ConnectedWorkout workout, WorkoutDetails? info, ActivityCheckIn? existing = null,
                bool separate = false, bool enrich = false) =>
                db.TryImportWorkout(day, workout, null, zone, now, info, existing, separate, enrich);
            void Reject(Action f)
            {
                try { f(); }
                catch (InvalidDataException) { return; }
                throw new InvalidOperationException("Expected an invalid selection");
            }
            Reject(() => Save(run, details));
            Reject(() => Save(run, details, link with { Minutes = 31 }));
            Reject(() => Save(run, details with { Kind = "Cycling" }, link));
            Check(Save(run, details, link) && !Save(run, details), "explicitly link once and roll back bad details");
            var linked = db.ReadWorkoutHistory(day, day).Entries.Single(x => x.Key != null);
            Check(linked.Activity == link && linked.Details == details && linked.Source == "Sample Fitness" &&
                linked.Activity.Energy == null && linked.Description.Contains("6:00 /km"), "preserve manual entry and timed metrics");
            var walk = run with { Id = "walk", Name = "Walking", Start = start.AddHours(1), End = start.AddMinutes(90) };
            Check(Save(walk, null, separate: true), "choose a separate entry");
            using (var old = new SqliteConnection($"Data Source={path}"))
            {
                old.Open();
                using var command = old.CreateCommand();
                command.CommandText = "DROP TABLE workout_details; PRAGMA user_version=37;";
                command.ExecuteNonQuery();
            }
            db = new DiaryStore(path);
            Check(Save(run, details, enrich: true) && !Save(run, details, enrich: true) &&
                !Save(walk with { Id = "mirror" }, partial with { Kind = "Walking" }, enrich: true),
                "upgrade previous imports and enrich exact session only once");
            var result = db.ReadWorkoutHistory(week.Start, week.End);
            var bars = result.Breakdown();
            Check(result.Entries.Length == 3 && bars.Length == 2 && bars[0].Name == "Walking" && bars[0].Minutes == 60 &&
                Math.Abs(bars.Sum(b => b.Fraction) - 1) < 0.000001 &&
                db.ReadWorkoutHistory(month.Start, month.End).Entries.Length == 4, "chart totals and date filter");
            using var archive = new MemoryStream();
            db.ExportBackup(archive, directory.FullName, DateTimeOffset.Now);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, directory.FullName);
            var restored = new DiaryStore(Path.Combine(directory.FullName, "restored.db"));
            restored.RestoreAndroidBackup(prepared, directory.FullName, null);
            Check(restored.ReadWorkoutHistory(day, day).Entries.Single(x => x.Key == run.Key) == linked, "details survive restore");
            restored.DeleteActivity(link);
            Check(restored.TryImportWorkout(day, run, null, zone, now, details), "confirmed deletion also removes the old link");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
        Console.WriteLine("Android workout history passed for date ranges, chart totals, scoped readings, matching, migration and restore.");
    }
}
