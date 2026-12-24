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
        internal DateOnly First = Today;
        internal DateOnly Last = Today;
        internal TimeZoneInfo Zone = TimeZoneInfo.Utc;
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
            Check(id == Expected && window.Start <= HealthDay.For(First.AddDays(-1), Zone).Start &&
                window.Start >= HealthDay.For(First, Zone).Start.AddHours(-25) &&
                window.End == HealthDay.For(Last, Zone).End, "include the previous evening");
            Calls.Add(HealthMeasure.Sleep);
            return Task.FromResult(Nights);
        }
    }

    internal static async Task RunAsync()
    {
        await CheckWatchExpansionAsync();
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
        var timedOut = await ConnectedOverview.ReadAsync(Today, Now, TimeZoneInfo.Utc, Watch.Id, selected,
            provider, default, trends: true, timeBudget: TimeSpan.Zero);
        Check(provider.Calls.Count == 0 && timedOut.All(t => t.Reading.State ==
            (t.Reading.Info.Metric == HealthMeasure.RestingHeartRate ? HealthReadState.NoPermission : HealthReadState.Failed)),
            "one expired watch budget must cover the entire history and preserve denial status");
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
        await CheckTrendsAsync();
        await CheckSleepAsync();

        var legacy = JsonSerializer.SerializeToNode(new OverviewSettings { Health = OverviewSettings.HealthCards.Reverse().ToArray() },
            DiaryJsonContext.Default.OverviewSettings)!.AsObject();
        legacy.Remove("Connected");
        legacy.Remove("ConnectedTrends");
        legacy.Remove("ConnectedChanges");
        var old = JsonSerializer.Deserialize(legacy.ToJsonString(), DiaryJsonContext.Default.OverviewSettings)!;
        Check(old.Valid && old.Health[0] == "Activity" && old.Connected.Length == 0 && !old.ConnectedChanges && !old.ConnectedTrends &&
            !(old with { Connected = [(HealthMeasure)999] }).Valid &&
            !(old with { Connected = [HealthMeasure.Weight, HealthMeasure.Weight] }).Valid, "opt-in and layout validation");
        legacy["Connected"] = JsonSerializer.SerializeToNode(new OverviewSettings { Connected = selected },
            DiaryJsonContext.Default.OverviewSettings)!["Connected"]!.DeepClone();
        var previous = JsonSerializer.Deserialize(legacy.ToJsonString(), DiaryJsonContext.Default.OverviewSettings)!;
        Check(previous.Valid && previous.Connected.SequenceEqual(selected) && !previous.ConnectedChanges && !previous.ConnectedTrends,
            "preserve the v0.7.157 tile order with both options initially off");
        var dir = Directory.CreateTempSubdirectory("connected-158-");
        try
        {
            var store = new DiaryStore(Path.Combine(dir.FullName, "overview.sqlite"));
            var watch = new DashboardSettings { WatchStyle = DashboardWatchStyle.Detailed,
                Watch = [HealthMeasure.RestingHeartRate, HealthMeasure.Weight, HealthMeasure.Distance] };
            store.SaveDashboardSettings(watch);
            store.ChangeOverview(s => s with { Connected = selected, Hidden = ["Activity"], ConnectedChanges = true, ConnectedTrends = true });
            using var stream = new MemoryStream();
            store.StageVerifiedBackup(stream, dir.FullName, Now);
            using var backup = DiaryStore.PrepareAndroidBackup(stream, dir.FullName);
            store.ChangeOverview(_ => new());
            store.SaveDashboardSettings(new());
            store.RestoreAndroidBackup(backup, dir.FullName, s => s.CopyTo(Stream.Null));
            var layout = store.ReadDashboardSettings();
            Check(layout.WatchStyle == watch.WatchStyle && layout.Watch.SequenceEqual(watch.Watch), "Dashboard backup round trip");
            var saved = store.ReadHealthOverview(Today);
            Check(saved.Layout.Connected.SequenceEqual(selected) && saved.Layout.Hidden.SequenceEqual(["Activity"]) &&
                saved.Layout.ConnectedTrends && saved.Layout.ConnectedChanges &&
                saved.ActiveMinutes == 0 && saved.FoodCount == 0 && saved.History.Count == 0, "restore choices only");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
        Console.WriteLine("v0.7.158 connected tile preferences passed for Android backup, restore and upgrade defaults.");
    }

    private static async Task CheckWatchExpansionAsync()
    {
        var dashboard = new DashboardSettings();
        Check(dashboard.IsValid && dashboard.WatchStyle == DashboardWatchStyle.Standard &&
            dashboard.Watch.SequenceEqual(HealthMeasureInfo.Dashboard.Select(m => m.Metric)), "default activity layout");
        Check(!(dashboard with { Watch = [] }).IsValid && !(dashboard with { Watch = [HealthMeasure.BodyFat] }).IsValid &&
            !(dashboard with { WatchStyle = (DashboardWatchStyle)4 }).IsValid &&
            !(dashboard with { Watch = [HealthMeasure.Distance, HealthMeasure.Distance] }).IsValid &&
            !(dashboard with { Watch = HealthMeasureInfo.ChartTypes.Select(t => t.Metric).ToArray() }).IsValid, "watch validation");
        var legacy = JsonSerializer.Serialize(dashboard, DiaryJsonContext.Default.DashboardSettings);
        var node = System.Text.Json.Nodes.JsonNode.Parse(legacy)!.AsObject();
        node.Remove("Watch");
        node.Remove("WatchStyle");
        var restored = JsonSerializer.Deserialize(node.ToJsonString(), DiaryJsonContext.Default.DashboardSettings);
        Check(restored is { IsValid: true } && restored.Watch.SequenceEqual(dashboard.Watch), "older dashboard settings");

        var scale = new HealthSource("scale", "Test watch");
        var preferences = new HealthSourcePlan(Watch.Id, new Dictionary<HealthMeasure, string?>
            { [HealthMeasure.Weight] = scale.Id, [HealthMeasure.BodyFat] = null });
        var seen = new Dictionary<HealthMeasure, string?>();
        var readings = await HealthConnectSummary.ReadAsync(HealthDay.For(Today, TimeZoneInfo.Utc), Watch.Id,
            i => i.Metric != HealthMeasure.Sleep, (m, day, id, ct) =>
            {
                seen.Add(m, id);
                return Task.FromResult<HealthValue?>(new(12, [scale], Now));
            }, default, [ConnectedOverview.Info(HealthMeasure.Steps), HealthMeasureInfo.Sleep, HealthMeasureInfo.Weight,
                ConnectedOverview.Info(HealthMeasure.BodyFat)], preferences);
        Check(seen.Count == 3 && seen[HealthMeasure.Steps] == Watch.Id && seen[HealthMeasure.Weight] == scale.Id &&
            seen[HealthMeasure.BodyFat] == null && readings[0].State == HealthReadState.Failed &&
            readings[1].State == HealthReadState.NoPermission && readings.Skip(2).All(r => r.State == HealthReadState.Available),
            "independent filters, explicit all sources, mismatched origin and denial");
        HealthMeasure[] added = [HealthMeasure.BloodPressure, HealthMeasure.BloodGlucose, HealthMeasure.BodyFat];
        var provider = new Provider
        {
            Read = (metric, range) => metric switch
            {
                HealthMeasure.BloodPressure => new(118, [Watch], range.Start, range.Start.Date == Now.Date ? 75 : 77),
                HealthMeasure.BodyFat => new(range.Start.Date == Now.Date ? 19 : 20, [Watch], range.Start),
                _ => new(5, [Watch], range.Start)
            }
        };
        var result = await ConnectedOverview.ReadAsync(Today, Now, TimeZoneInfo.Utc, Watch.Id, added, provider, default, true, true);
        var unit = WeightUnit.Kilograms;
        Check(result.Length == 3 && result.All(t => t.Days.Length == 7 && t.Days.All(d => d.Reading?.Value != null)) &&
            result[0].Change(unit) == "0/−2 mmHg" && result[1].Change(unit) == "No change" && result[2].Change(unit) == "−1 pp",
            "new biometric history and paired pressure changes");
        provider.Read = (_, _) => new(110, [Watch], Now.AddDays(-1));
        Check((await ConnectedOverview.ReadAsync(Today, Now, TimeZoneInfo.Utc, Watch.Id, added, provider, default))
            .All(t => t.Reading.State == HealthReadState.Failed), "stale biometric values excluded");
        Console.WriteLine("v0.7.159–161 Android Dashboard layouts, connected biometrics and measurement sources passed.");
        MobileHealthReviewChecks.Run(Today);
    }

    private static async Task CheckTrendsAsync()
    {
        var p = new Provider();
        var zone = TimeZoneInfo.Utc;
        var goals = new ActivityGoals(8000, 6, 400, 480);
        Task<ConnectedTile[]> Load(HealthMeasure[] types, bool graphs, bool changes, DateOnly? day = null) =>
            ConnectedOverview.ReadAsync(day ?? Today, Now, zone, p.Expected, types, p, default, graphs, changes);
        var other = new HealthSource("example.other", Watch.Name);
        p.Read = (metric, range) =>
        {
            int days = Today.DayNumber - DateOnly.FromDateTime(range.End.AddTicks(-1).UtcDateTime).DayNumber;
            return metric switch
            {
                HealthMeasure.Steps => days == 2 ? null : new(days == 0 ? 0 : 125, [Watch]),
                HealthMeasure.ActiveEnergy => new(450000, [Watch]),
                HealthMeasure.Distance => days == 0 ? new(3000, [Watch]) : null,
                HealthMeasure.HeartRate => new(74, days == 0 ? [Watch] : [other]),
                HealthMeasure.Weight when range.End - range.Start > TimeSpan.FromDays(1) => new(74000, [Watch], Now.AddDays(-3)),
                HealthMeasure.Weight when days == 6 => new(75000, [Watch], Now.AddDays(-6)),
                _ => null
            };
        };
        var compact = (await Load([HealthMeasure.Steps], false, false)).Single();
        Check(compact.Days.Length == 1 && p.Calls.Count == 1 && compact.Change(WeightUnit.Kilograms) == null,
            "compact stays a single-day read");
        p.Calls.Clear();
        var two = (await Load([HealthMeasure.Steps], false, true)).Single();
        Check(two.Days.Length == 2 && p.Calls.Count == 2 && two.Change(WeightUnit.Kilograms) == "−125 steps" &&
            two.GoalProgress(goals) == 0 && two.GoalProgress(new()) == null, "compare a real zero against yesterday");
        p.Calls.Clear();
        p.Expected = null;
        p.Denied.Add(HealthMeasure.RestingHeartRate);
        var rows = await Load([HealthMeasure.Steps, HealthMeasure.Distance, HealthMeasure.ActiveEnergy,
            HealthMeasure.HeartRate, HealthMeasure.Weight, HealthMeasure.RestingHeartRate], true, true);
        Check(rows[0].Days.Select(d => d.Date).SequenceEqual(Enumerable.Range(-6, 7).Select(Today.AddDays)) &&
            rows[0].Days[4].Reading?.State == HealthReadState.Empty && rows[0].Days[^1].Reading?.Value?.Number == 0 &&
            p.Calls.Count(m => m == HealthMeasure.Steps) == 7, "seven slots preserve gaps and recorded zeroes");
        Check(rows[1].GoalProgress(goals) == 0.5 && rows[1].Change(WeightUnit.Kilograms) == "No prior reading" &&
            rows[2].GoalProgress(goals) == 1 && rows[2].Change(WeightUnit.Kilograms) == "No change" &&
            rows[3].GoalProgress(goals) == null && rows[3].Change(WeightUnit.Kilograms) == "Source changed",
            "unit conversion, capped goals, missing prior day and distinct sources with the same display name");
        Check(rows[4].ChartDay == Today.AddDays(-3) && rows[4].Detail(zone).Contains("Last ") &&
            rows[4].Days.Where(d => d.Reading?.Value != null).Select(d => d.Date).SequenceEqual([Today.AddDays(-6), Today.AddDays(-3)]) &&
            rows[4].Change(WeightUnit.Kilograms) == null && p.Calls.Count(m => m == HealthMeasure.Weight) == 4,
            "never carry the latest weight across missing days");
        Check(rows[5].Days.Length == 0 && !p.Calls.Contains(HealthMeasure.RestingHeartRate), "never query blocked history");
        var selectedDay = Today.AddDays(-4);
        p.Read = (metric, range) =>
        {
            bool selected = range.Start == HealthDay.For(selectedDay, zone).Start;
            return metric switch
            {
                HealthMeasure.Distance => selected ? null : new(0, [Watch]),
                HealthMeasure.Steps => selected ? new(1000, [Watch]) : throw new TimeoutException(),
                HealthMeasure.ActiveEnergy => selected ? new(141400, [Watch]) : new(141600, [Watch]),
                HealthMeasure.HeartRate => new(74, []),
                _ => null
            };
        };
        var historical = await Load([HealthMeasure.Distance, HealthMeasure.Steps, HealthMeasure.ActiveEnergy, HealthMeasure.HeartRate],
            true, true, selectedDay);
        Check(historical[0].Detail(zone) == $"No reading · Last {selectedDay.AddDays(-1):MMM d}" &&
            historical[0].Days[^1].Date == selectedDay && historical[0].GoalProgress(goals) == null &&
            historical[0].Change(WeightUnit.Kilograms) == null, "date missing data relative to the selected day");
        Check(historical[1].Change(WeightUnit.Kilograms) == "Prior read failed" &&
            historical[2].Change(WeightUnit.Kilograms) == "No change" &&
            historical[3].Change(WeightUnit.Kilograms) == "Source unavailable",
            "no invented comparison on error, a rounded zero or missing source identity");
        p.Calls.Clear();
        p.Read = (_, _) => new(10, [Watch]);
        var oldest = (await Load([HealthMeasure.Steps], true, true, Today.AddDays(-27))).Single();
        Check(p.Calls.Count == 1 && oldest.Days.Take(6).All(d => d.Reading == null), "clip history to the provider range");
        p.Read = (_, _) => { if (p.Calls.Count >= 4) p.Denied.Add(HealthMeasure.Steps); return new(100, [Watch]); };
        var revoked = (await Load([HealthMeasure.Steps], true, true)).Single();
        Check(revoked.Reading.State == HealthReadState.NoPermission && revoked.Days.Length == 0,
            "discard the entire trend when access changes during a read");
        Console.WriteLine("v0.7.158 watch trends passed for scope, daily changes, source changes, access, goal bars and sparse weights.");
    }

    private static async Task CheckSleepAsync()
    {
        var utc = TimeZoneInfo.Utc;
        var night = new SleepSession(Watch, Now.AddHours(-15).AddMinutes(-50), Now.AddHours(-8).AddMinutes(-17), TimeSpan.Zero);
        var p = new Provider
        {
            Nights = new([night, night, new(Watch, Now.AddHours(-8), Now.AddHours(-8).AddMinutes(22), TimeSpan.Zero),
                new(Watch, Now.AddHours(-12), Now.AddHours(1), TimeSpan.Zero),
                new(Watch, night.Start.AddDays(-1), night.End.AddDays(-1), TimeSpan.FromMinutes(12))], false)
        };
        var day = HealthDay.For(Today, utc);
        var summary = await SleepInsights.LatestAsync(p, day, Now, utc, Watch.Id, default);
        Check(summary?.Number == TimeSpan.FromMinutes(453).TotalMilliseconds && summary.Measured == night.End,
            "23:10–06:43 belongs to the wake day, without the nap, duplicate or future session");
        p.First = Today.AddDays(-6);
        p.Calls.Clear();
        var tile = (await ConnectedOverview.ReadAsync(Today, Now, utc, Watch.Id, [HealthMeasure.Sleep], p,
            default, true, true)).Single();
        Check(p.Calls.SequenceEqual([HealthMeasure.Sleep]) && tile.Reading.Value?.Number == summary?.Number &&
            tile.Days.Count(d => d.Reading?.Value != null) == 2 && tile.Change(WeightUnit.Kilograms) == "+12 min" &&
            tile.GoalProgress(new(SleepMinutes: 480)) == 453d / 480, "one sleep query for all seven dates and a comparable prior night");
        p.Nights = p.Nights with { Partial = true };
        var partial = (await ConnectedOverview.ReadAsync(Today, Now, utc, Watch.Id, [HealthMeasure.Sleep], p,
            default, true, true)).Single();
        Check(partial.Partial && partial.GoalProgress(new(SleepMinutes: 480)) == null && partial.Change(WeightUnit.Kilograms) == null,
            "avoid interpreting incomplete readings");

        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var spring = new DateOnly(2026, 3, 8);
        p.Zone = zone;
        p.First = p.Last = spring;
        var start = new DateTimeOffset(2026, 3, 7, 23, 30, 0, TimeSpan.FromHours(-5));
        var end = new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.FromHours(-4));
        p.Nights = new([new(Watch, start, end, TimeSpan.FromMinutes(10)),
            new(Watch, start.AddHours(-7), start, TimeSpan.Zero)], false);
        var change = await SleepInsights.LatestAsync(p, HealthDay.For(spring, zone), Now, zone, Watch.Id, default);
        Check(change?.Measured == end && change.Number == TimeSpan.FromMinutes(410).TotalMilliseconds,
            "use elapsed time across DST, subtract awake time, filter by local wake date");
        Console.WriteLine("v0.7.158 consistent sleep passed for overnight sessions, DST, duplicates, naps, partial data and seven-day batching.");
    }
}
