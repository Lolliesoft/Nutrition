using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using System.Text.Json;

internal static class MobileConnectedOverviewChecks
{
    private static readonly HealthSource Watch = new("example.watch", "Test watch");
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException($"Connected overview · {reason}");
    }

    private sealed class Provider : IHealthDataProvider
    {
        internal readonly List<HealthMeasure> Calls = [];
        internal readonly HashSet<HealthMeasure> Denied = [];
        internal Func<HealthMeasure, HealthDay, HealthValue?> Read = (_, _) => null;
        internal SleepBatch Nights = new([], false);
        internal string? Expected = Watch.Id;
        public bool Available { get; set; } = true;
        public string Name => "Test";
        public string Privacy => "";
        public string UnavailableMessage => "";
        public bool Allowed(HealthMeasureInfo info) => Available && !Denied.Contains(info.Metric);
        public bool CanReadWorkouts => false;
        public Task RequestAsync() => throw new NotSupportedException();
        public Task RequestWorkoutsAsync() => throw new NotSupportedException();
        public bool Manage() => throw new NotSupportedException();
        public HealthSource Resolve(string id) => Watch;
        public Task<WorkoutBatch> ReadWorkoutsAsync(HealthDay window, CancellationToken token) => throw new NotSupportedException();
        public Task<HealthSourceBatch> FindSourcesAsync(HealthMeasure metric, HealthDay range, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<HealthValue?> ReadAsync(HealthMeasure metric, HealthDay window, string? id, CancellationToken token)
        {
            Check(!Denied.Contains(metric) && id == Expected && metric != HealthMeasure.Sleep, "read scope");
            Calls.Add(metric);
            return Task.FromResult(Read(metric, window));
        }

        public Task<SleepBatch> ReadNightsAsync(HealthDay window, string? id, CancellationToken token)
        {
            Check(id == Expected && window.Start == HealthDay.For(Today.AddDays(-1), TimeZoneInfo.Utc).Start &&
                window.End == HealthDay.For(Today, TimeZoneInfo.Utc).End, "include the previous evening");
            Calls.Add(HealthMeasure.Sleep);
            return Task.FromResult(Nights);
        }
    }

    internal static async Task RunAsync()
    {
        HealthMeasure[] selected = [HealthMeasure.Weight, HealthMeasure.Sleep, HealthMeasure.Steps,
            HealthMeasure.RestingHeartRate, HealthMeasure.Distance, HealthMeasure.HeartRate, HealthMeasure.ActiveEnergy];
        var provider = new Provider();
        Task<ConnectedTile[]> Load(DateOnly day, HealthMeasure[] types, CancellationToken token = default) =>
            ConnectedOverview.ReadAsync(day, Now, TimeZoneInfo.Utc, provider.Expected, types, provider, token);
        Check((await Load(Today, [])).Length == 0 && (await Load(Today.AddDays(-28), selected)).Length == 0 &&
            (await Load(Today.AddDays(1), selected)).Length == 0 && provider.Calls.Count == 0, "optional and bounded");
        provider.Available = false;
        Check((await Load(Today, selected)).Length == 0 && provider.Calls.Count == 0, "unavailable provider");
        provider.Available = true;
        provider.Denied.Add(HealthMeasure.RestingHeartRate);
        var other = new HealthSource("other", Watch.Name);
        provider.Nights = new([
            new(Watch, Now.AddHours(-16), Now.AddHours(-8), TimeSpan.FromMinutes(10)),
            new(Watch, Now.AddHours(-3), Now.AddHours(-2), TimeSpan.Zero),
            new(Watch, Now.AddHours(-2), Now.AddHours(8), TimeSpan.Zero),
            new(other, Now.AddHours(-19), Now.AddHours(-8), TimeSpan.Zero)], true);
        provider.Read = (metric, range) => metric switch
        {
            HealthMeasure.Steps => new(0, [Watch]),
            HealthMeasure.HeartRate => new(70, [Watch]),
            HealthMeasure.ActiveEnergy => throw new IOException(),
            HealthMeasure.Weight => new(73500, [Watch], Now.AddDays(-4)),
            _ => null
        };
        var tiles = await Load(Today, selected);
        Check(tiles.Select(t => t.Reading.Info.Metric).SequenceEqual(selected) && provider.Calls.Count == 6,
            "render the saved order and read only permitted types");
        Check(tiles[0].ChartDay == Today.AddDays(-4) && tiles[0].Detail(TimeZoneInfo.Utc).Contains(Watch.Name) &&
            tiles[0].Detail(TimeZoneInfo.Utc).Contains(Today.AddDays(-4).ToString("MMM d")), "dated weight");
        Check(tiles[1].Partial && tiles[1].Reading.Value?.Number == TimeSpan.FromMinutes(470).TotalMilliseconds &&
            tiles[1].ChartDay == Today, "main completed sleep without naps, duplicates or awake minutes");
        Check(tiles[2].Reading.Value?.Number == 0 && tiles[3].Reading.State == HealthReadState.NoPermission &&
            tiles[4].Reading.State == HealthReadState.Empty && tiles[5].Reading.Value?.Number == 70 &&
            tiles[6].Reading.State == HealthReadState.Failed, "zero, access, empty, heart rate and failure are distinct");

        provider.Read = (_, range) =>
        {
            Check(range.Start == HealthDay.For(Today.AddDays(-27), TimeZoneInfo.Utc).Start &&
                range.End == HealthDay.For(Today.AddDays(-2), TimeZoneInfo.Utc).End, "bounded weight range");
            return new(70000, [Watch], Now);
        };
        Check((await Load(Today.AddDays(-2), [HealthMeasure.Weight])).Single().Reading.State == HealthReadState.Failed,
            "discard newer weight on past date");
        provider.Read = (_, _) => new(1000, [other]);
        Check((await Load(Today, [HealthMeasure.Steps])).Single().Reading.State == HealthReadState.Failed,
            "require matching provider identity even for the same display name");
        provider.Expected = null;
        provider.Read = (metric, _) =>
        {
            if (metric == HealthMeasure.Distance) provider.Denied.Add(HealthMeasure.Steps);
            return new(2000, [other]);
        };
        var changed = await Load(Today, [HealthMeasure.Steps, HealthMeasure.Distance]);
        Check(changed[0].Reading is { State: HealthReadState.NoPermission, Value: null } &&
            changed[1].Reading.Value?.Number == 2000, "recheck permission after the last result");
        using var cancel = new CancellationTokenSource();
        provider.Read = (_, _) => { cancel.Cancel(); return null; };
        try
        {
            await Load(Today, [HealthMeasure.Weight], cancel.Token);
            throw new InvalidOperationException("Cancellation ignored");
        }
        catch (OperationCanceledException) { }
        Console.WriteLine("v0.7.157 connected tiles passed for sleep, source, access changes, zeroes, dates, weight and cancellation.");

        var legacy = JsonSerializer.SerializeToNode(new OverviewSettings { Health = OverviewSettings.HealthCards.Reverse().ToArray() },
            DiaryJsonContext.Default.OverviewSettings)!.AsObject();
        legacy.Remove("Connected");
        var old = JsonSerializer.Deserialize(legacy.ToJsonString(), DiaryJsonContext.Default.OverviewSettings)!;
        Check(old.Valid && old.Health[0] == "Activity" && old.Connected.Length == 0 &&
            !(old with { Connected = [HealthMeasure.BodyFat] }).Valid &&
            !(old with { Connected = [HealthMeasure.Weight, HealthMeasure.Weight] }).Valid, "opt-in and layout validation");
        var dir = Directory.CreateTempSubdirectory("connected-157-");
        try
        {
            var store = new DiaryStore(Path.Combine(dir.FullName, "overview.sqlite"));
            store.ChangeOverview(s => s with { Connected = selected, Hidden = ["Activity"] });
            using var stream = new MemoryStream();
            store.StageVerifiedBackup(stream, dir.FullName, Now);
            using var backup = DiaryStore.PrepareAndroidBackup(stream, dir.FullName);
            store.ChangeOverview(_ => new());
            store.RestoreAndroidBackup(backup, dir.FullName, s => s.CopyTo(Stream.Null));
            var saved = store.ReadHealthOverview(Today);
            Check(saved.Layout.Connected.SequenceEqual(selected) && saved.Layout.Hidden.SequenceEqual(["Activity"]) &&
                saved.ActiveMinutes == 0 && saved.FoodCount == 0 && saved.History.Count == 0, "restore choices only");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
        Console.WriteLine("v0.7.157 connected tile preferences passed for Android backup, restore and upgrade defaults.");
    }
}
