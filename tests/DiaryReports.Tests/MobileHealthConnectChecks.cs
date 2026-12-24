using CalorieContext.Mobile;
using System.Globalization;

internal static class MobileHealthConnectChecks
{
    private static readonly HealthSource Garmin = new("com.garmin.android.apps.connectmobile", "Garmin Connect");
    private static readonly HealthSource Samsung = new("com.sec.android.app.shealth", "Samsung Health");

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("Health Connect · " + what);
    }

    private static async Task CompareActivityAsync(HealthDay window)
    {
        static HealthSource Known(string id) => HealthSource.AndroidOrigin(id,
            _ => throw new InvalidOperationException("A known source should not require package visibility."));
        var fitbit = Known("com.fitbit.FitbitMobile");
        Check(Known(Garmin.Id) == Garmin && Known(Samsung.Id) == Samsung && fitbit.Name == "Google Health (Fitbit)" &&
            HealthSource.AndroidOrigin("other", _ => "My app").Name == "My app", "friendly app names even with package restrictions");
        var phone = Known("com.android.healthconnect.phone.device1");
        var other = Known("com.android.healthconnect.phone.device2");
        var steps = HealthMeasureInfo.Activity.Single(t => t.Metric == HealthMeasure.Steps);
        var energy = HealthMeasureInfo.Activity.Single(t => t.Metric == HealthMeasure.ActiveEnergy);
        var distance = HealthMeasureInfo.Activity.Single(t => t.Metric == HealthMeasure.Distance);
        var sources = new HealthSources([
            new(Garmin, [steps, energy, distance, HealthMeasureInfo.Sleep]),
            new(fitbit, [steps, energy, distance]),
            new(Samsung, [steps, distance]),
            new(phone, [HealthMeasureInfo.Weight]),
            new(other, [HealthMeasureInfo.Weight])
        ], false);
        Check(sources.DisplayName(phone) == "Android phone (1)" && sources.DisplayName(other) == "Android phone (2)"
            && !sources.HasActivity(t => t == HealthMeasureInfo.Sleep) && sources.HasActivity(t => t == energy),
            "stable, private names and activity-only comparisons");
        int reads = 0;
        var apps = await sources.CompareActivityAsync(window, _ => true, (metric, range, id, _) =>
        {
            Check(range == window && id != null && HealthMeasureInfo.Activity.Any(t => t.Metric == metric),
                "comparison requests only the selected day's filtered activity");
            reads++;
            return Task.FromResult<HealthValue?>((id, metric) switch
            {
                (_, HealthMeasure.Steps) => new(500, [Known(id!)]),
                ("com.fitbit.FitbitMobile", HealthMeasure.ActiveEnergy) => new(0, [fitbit]),
                ("com.fitbit.FitbitMobile", HealthMeasure.Distance) => new(300, [Samsung, fitbit]),
                ("com.sec.android.app.shealth", HealthMeasure.Distance) => throw new UnauthorizedAccessException(),
                (_, HealthMeasure.Distance) => null,
                _ => new(120000, [Known(id!)])
            });
        }, default);
        var plan = new HealthSourcePlan(Garmin.Id, new Dictionary<HealthMeasure, string?> { [HealthMeasure.Steps] = Samsung.Id });
        Check(reads == 8 && apps.Length == 3 &&
            apps.All(app => app.Readings.Single(row => row.Info == steps).Value?.Number == 500) &&
            apps[0].Readings.Single(row => row.Info == distance).State == HealthReadState.Empty &&
            apps.Skip(1).All(app => app.Readings.Single(row => row.Info == distance).State == HealthReadState.Failed),
            "overlapping apps stay separate, mixed origins and failures do not become zero totals");
        Check(apps[0].Changes(plan, _ => true).SequenceEqual([HealthMeasure.Steps]) &&
            apps[1].Changes(plan, _ => true).SequenceEqual([HealthMeasure.Steps, HealthMeasure.ActiveEnergy]) &&
            apps[1].Changes(plan, t => t != steps).SequenceEqual([HealthMeasure.ActiveEnergy]) &&
            apps[2].Changes(plan, _ => true).Length == 0 && plan.Id(HealthMeasure.Steps) == Samsung.Id,
            "draft only new authorized readings including zero, without replacing a saved preference");
        bool allowed = true;
        var revoked = await sources.CompareActivityAsync(window, t => t == steps && allowed, (_, _, id, _) =>
        {
            if (id == fitbit.Id) allowed = false;
            return Task.FromResult<HealthValue?>(new(500, [Known(id!)]));
        }, default);
        Check(revoked.Length == 0, "recheck earlier apps after permission changes");
        var timedOut = await sources.CompareActivityAsync(window, t => t == energy, (_, _, _, _) =>
            throw new InvalidOperationException("No reads after the deadline"), default, TimeSpan.Zero);
        Check(timedOut.Length == 2 && timedOut.All(r => r.Readings.Single().State == HealthReadState.Failed),
            "time-limited comparison reports unavailable totals instead of silently dropping sources");
        using var stop = new CancellationTokenSource();
        try
        {
            await sources.CompareActivityAsync(window, _ => true, (_, _, _, _) =>
            {
                stop.Cancel();
                return Task.FromResult<HealthValue?>(new(5, [Garmin]));
            }, stop.Token);
            throw new InvalidOperationException("An obsolete source comparison was displayed.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Console.WriteLine("v0.7.345 Health Connect passed for per-app activity, zeroes, incomplete access, overlapping totals, source preferences and cancellation.");
    }

    private static async Task CheckSourcesAsync(HealthDay window)
    {
        Check(HealthSources.InitialSelection(null, false, Garmin.Id) == "" &&
            HealthSources.InitialSelection(null, true, Garmin.Id) == Garmin.Id &&
            HealthSources.InitialSelection(false, true, Garmin.Id) == "" &&
            HealthSources.InitialSelection(true, false, Garmin.Id) == Garmin.Id, "fresh and upgraded source choices");

        var scale = new HealthSource("local.scale", "Scale");
        var second = new HealthSource("other.scale", "Scale");
        var steps = HealthMeasureInfo.Activity[0];
        var weight = HealthMeasureInfo.Weight;
        HealthRead[] day = [new(steps, HealthReadState.Available, new(321, [Samsung]))];
        var permitted = new HashSet<HealthMeasureInfo> { steps, weight };
        var hung = new TaskCompletionSource<HealthSourceBatch>(TaskCreationOptions.RunContinuationsAsynchronously);
        var partial = await HealthSources.DiscoverAsync(window, day, permitted.Contains,
            (_, _, _) => hung.Task, default, TimeSpan.FromMilliseconds(35)).WaitAsync(TimeSpan.FromSeconds(3));
        hung.SetResult(new([Garmin]));
        Check(partial.Incomplete && partial.Options.Single().Source == Samsung,
            "time-limited source discovery retains displayed readings and ignores late callbacks");

        var slow = new TaskCompletionSource<HealthValue?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var reads = await HealthConnectSummary.ReadAsync(window, Garmin.Id, i => i != weight,
            (_, _, _, _) => ++calls == 1 ? Task.FromResult<HealthValue?>(new(456, [Garmin])) : slow.Task,
            default, [steps, HealthMeasureInfo.Sleep, HealthMeasureInfo.Activity[1], weight],
            timeBudget: TimeSpan.FromMilliseconds(150)).WaitAsync(TimeSpan.FromSeconds(5));
        slow.TrySetResult(new(8, [Garmin]));
        Check(calls == 2 && reads is [{ Value.Number: 456 }, { State: HealthReadState.Failed, Value: null },
                { State: HealthReadState.Failed, Value: null }, { State: HealthReadState.NoPermission }],
            "a slow watch retains successful measurements and distinguishes timeout from permission denial");
        HealthRead[] absent = [new(steps, HealthReadState.Empty)];
        var selected = new HealthSourcePlan(Garmin.Id, new Dictionary<HealthMeasure, string?>());
        Check(partial.MissingHint(absent, selected)?.Contains("Samsung Health") == true &&
            partial.MissingHint(day, selected) == null && partial.MissingHint([new(steps, HealthReadState.NoPermission)], selected) == null &&
            partial.MissingHint(absent, new HealthSourcePlan(null, selected.Overrides)) == null &&
            partial.MissingHint(absent, new HealthSourcePlan(Samsung.Id, selected.Overrides)) == null,
            "only hint at an alternate known source for a missing filtered measurement");
        var declined = await HealthSources.DiscoverAsync(window, day, permitted.Contains,
            (_, _, _) => Task.FromCanceled<HealthSourceBatch>(new CancellationToken(true)), default);
        Check(declined.Incomplete && declined.Options.Single().Source == Samsung,
            "provider cancellation is independent of leaving the screen");
        var scan = await HealthSources.DiscoverAsync(window, day, permitted.Contains, (metric, range, _) =>
        {
            Check(range == window, "search range");
            return Task.FromResult<HealthSourceBatch>(metric switch
            {
                HealthMeasure.Steps => new([Garmin, Garmin, new("", "Missing")]),
                HealthMeasure.Weight => new([scale, second, Garmin], Incomplete: true),
                _ => throw new InvalidOperationException("Searched without access")
            });
        }, default);
        Check(scan.Incomplete && scan.Options.Length == 4 &&
            scan.Options.Single(o => o.Source == Garmin).Types.SequenceEqual(new[] { steps, weight }) &&
            scan.Options.Any(o => o.Source == Samsung) && scan.Options.Count(o => o.Source.Name == "Scale") == 2,
            "merge present and recent sources, group by identifier, preserve collisions and report a limited scan");

        var results = await HealthConnectSummary.ReadAsync(window, scale.Id, permitted.Contains,
            (metric, _, id, _) =>
            {
                Check(id == scale.Id, "send selected app identifier");
                return Task.FromResult<HealthValue?>(metric == HealthMeasure.Weight ? new(78400, [scale]) : new(3, [second]));
            }, default);
        Check(results.Single(r => r.Info == steps).State == HealthReadState.Failed &&
            results.Single(r => r.Info == weight).Value?.Sources == "Scale", "reject different origin with identical label");

        var changed = await HealthSources.DiscoverAsync(window, day, permitted.Contains, (metric, _, _) =>
        {
            if (metric == HealthMeasure.Steps) return Task.FromResult(new HealthSourceBatch([Garmin]));
            permitted.Remove(steps);
            throw new IOException();
        }, default);
        Check(changed.Incomplete && changed.Options.Length == 0, "drop revoked sources and isolate search failures");
        var empty = await HealthSources.DiscoverAsync(window, [], _ => false,
            (_, _, _) => throw new InvalidOperationException("Denied search"), default);
        Check(!empty.Incomplete && empty.Options.Length == 0, "no phantom apps");

        using var cancel = new CancellationTokenSource();
        try
        {
            await HealthSources.DiscoverAsync(window, day, _ => true, (_, _, _) =>
            {
                cancel.Cancel();
                return Task.FromResult(new HealthSourceBatch([Samsung]));
            }, cancel.Token);
            throw new InvalidOperationException("Stale sources returned after cancellation");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    }

    internal static async Task RunAsync()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var spring = HealthDay.For(new(2026, 3, 8), zone);
        var fall = HealthDay.For(new(2026, 11, 1), zone);
        Check(spring.End - spring.Start == TimeSpan.FromHours(23) && fall.End - fall.Start == TimeSpan.FromHours(25)
            && spring.End == HealthDay.For(new(2026, 3, 9), zone).Start, "local calendar boundaries");
        Check(HealthMeasureInfo.All.Select(i => i.Metric).Distinct().Count() == Enum.GetValues<HealthMeasure>().Length &&
            HealthMeasureInfo.All.All(i => !string.IsNullOrWhiteSpace(i.Name)), "complete measurement definitions");
        await CheckSourcesAsync(spring);
        await CompareActivityAsync(spring);
        await CheckRefreshAsync(spring, fall);

        var seen = new List<HealthMeasure>();
        Task<HealthValue?> Read(HealthMeasure metric, HealthDay day, string? source, CancellationToken token)
        {
            seen.Add(metric);
            Check(day == spring && source == Garmin.Id, "single day and Garmin filter");
            return Task.FromResult<HealthValue?>(metric switch
            {
                HealthMeasure.Distance => null,
                HealthMeasure.ActiveEnergy => throw new IOException(),
                HealthMeasure.Sleep => throw new TimeoutException(),
                HealthMeasure.HeartRate => new(80, [Samsung, Garmin]),
                HealthMeasure.Weight => new(72500, [Garmin]),
                _ => new(0, [Garmin])
            });
        }

        var denied = await HealthConnectSummary.ReadAsync(spring, Garmin.Id, _ => false, Read, default);
        Check(seen.Count == 0 && denied.All(r => r.State == HealthReadState.NoPermission), "no reads when denied");
        var partial = await HealthConnectSummary.ReadAsync(spring, Garmin.Id,
            i => i.Metric != HealthMeasure.BodyFat, Read, default);
        HealthRead Result(HealthMeasure metric) => partial.Single(row => row.Info.Metric == metric);
        Check(!seen.Contains(HealthMeasure.BodyFat) && seen.Count == HealthMeasureInfo.All.Length - 1 && seen.Distinct().Count() == seen.Count,
            "only permitted types requested once");
        Check(Result(HealthMeasure.Steps).Value is { Number: 0, Sources: "Garmin Connect" }
            && Result(HealthMeasure.Distance).State == HealthReadState.Empty &&
            Result(HealthMeasure.BodyFat).State == HealthReadState.NoPermission, "zero, empty and access off differ");
        Check(Result(HealthMeasure.HeartRate).State == HealthReadState.Failed &&
            Result(HealthMeasure.HeartRate).Value == null && Result(HealthMeasure.ActiveEnergy).State == HealthReadState.Failed &&
            Result(HealthMeasure.Sleep).State == HealthReadState.Failed && Result(HealthMeasure.Weight).Value != null,
            "reject mixed Garmin results and isolate provider errors");
        bool stepsAllowed = true;
        var all = await HealthConnectSummary.ReadAsync(fall, null, i => stepsAllowed || i.Metric != HealthMeasure.Steps,
            (metric, day, source, _) =>
            {
                Check(source == null && day == fall, "system aggregation");
                if (metric == HealthMeasure.Distance) stepsAllowed = false;
                return Task.FromResult<HealthValue?>(new(12, [Garmin, Samsung]));
            }, default);
        Check(all.Single(r => r.Info.Metric == HealthMeasure.Steps) is { State: HealthReadState.NoPermission, Value: null }
            && all.Single(r => r.Info.Metric == HealthMeasure.Distance).Value?.Sources == "Garmin Connect · Samsung Health",
            "drop revoked result and preserve provider attribution");

        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try
        {
            await HealthConnectSummary.ReadAsync(spring, Garmin.Id, _ => true, Read, stop.Token);
            throw new InvalidOperationException("Cancelled reads must not complete.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Check(seen.Count == HealthMeasureInfo.All.Length - 1, "cancel before provider call");
        var missingOrigin = await HealthConnectSummary.ReadAsync(spring, Garmin.Id, _ => true,
            (_, _, _, _) => Task.FromResult<HealthValue?>(new(812, [])), default, HealthMeasureInfo.Activity);
        Check(missingOrigin.All(item => item.State == HealthReadState.Failed && item.Value == null),
            "do not attribute unverified activity to Garmin");
        Check(new HealthValue(200, [new("android", "Android phone"), new("phone2", "Android phone"), Garmin])
            .Sources == "Android phone · Garmin Connect", "hide device identifiers and combine phone labels");

        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            static string Format(HealthMeasure m, double value) => new HealthValue(value, []).Format(m, WeightUnit.Kilograms);
            Check(Format(HealthMeasure.ActiveEnergy, 171300) == "171 kcal" &&
                Format(HealthMeasure.Distance, 2720) == "2.72 km" && Format(HealthMeasure.Distance, 500) == "500 m" &&
                Format(HealthMeasure.Sleep, 22500000) == "6 h 15 min" && Format(HealthMeasure.BodyFat, 18.5) == "18.5%" &&
                Format(HealthMeasure.HeartRate, 72) == "72 bpm" && Format(HealthMeasure.Weight, 72500) == "72.5 kg" &&
                Result(HealthMeasure.Weight).Value!.Format(HealthMeasure.Weight, WeightUnit.Pounds) ==
                new WeightCheckIn(default, 72.5, WeightUnit.Kilograms).Format(WeightUnit.Pounds), "platform units");
        }
        finally { CultureInfo.CurrentCulture = saved; }
        await CheckHistoryAsync(spring);
        CheckWeight(zone, spring);
        await MobileConnectedActivityChecks.RunAsync();
        Console.WriteLine("Android Health Connect passed for permissions, app discovery, filter migration, source isolation, history, time boundaries, confirmed weight import and backup.");
    }

    private static async Task CheckRefreshAsync(HealthDay day, HealthDay other)
    {
        var steps = HealthMeasureInfo.Activity[0];
        var distance = HealthMeasureInfo.Activity[1];
        var plan = new HealthSourcePlan(Garmin.Id, new Dictionary<HealthMeasure, string?>());
        var cache = new HealthReadCache();
        bool allowed = true;
        int calls = 0;
        Task<HealthRead[]> Read(HealthDay window, HealthMeasureInfo[] types, double count, bool force = false) =>
            cache.ReadAsync(window, plan, types, i => allowed || i != steps, (_, _, id, _) =>
            {
                calls++;
                Check(id == Garmin.Id, "keep the selected source on refresh");
                return Task.FromResult<HealthValue?>(new(count, [Garmin, Garmin]));
            }, () => true, default, force);

        var first = await Read(day, [steps, steps, distance], 0);
        var checkedAt = cache.CheckedAt(day, plan, [steps]);
        Check(calls == 2 && first is [{ Value.Number: 0, Value.Origins.Length: 1 }, { Value.Number: 0 }] &&
            checkedAt != null && (await Read(day, [steps], 10)).Single().Value?.Number == 0 && calls == 2 &&
            cache.CheckedAt(day, plan, [steps]) == checkedAt, "deduplicate measurements, retain real zeroes and do not retime cached readings");

        await Read(other, [steps], 100);
        var slow = new TaskCompletionSource<HealthValue?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var earlier = cache.ReadAsync(day, plan, [steps], _ => true, (_, _, _, _) => slow.Task, () => true, default, true);
        var later = await Read(day, [steps], 24, true);
        slow.SetResult(new(1, [Garmin]));
        Check((await earlier).Single().Value?.Number == 24 && later.Single().Value?.Number == 24 &&
            (await Read(day, [steps], 30)).Single().Value?.Number == 24,
            "an older response must never replace the user's newer sync");

        allowed = false;
        var denied = await Read(day, [steps, distance], 10);
        Check(denied is [{ State: HealthReadState.NoPermission, Value: null }, { Value.Number: 0 }] &&
            cache.CheckedAt(other, plan, [steps]) == null && cache.CheckedAt(day, plan, [steps]) == null,
            "revocation clears that measurement on every date without hiding other allowed measurements");
        allowed = true;
        Check((await Read(other, [steps], 5)).Single().Value?.Number == 5, "a new grant must get new data");
        var failed = await cache.ReadAsync(other, plan, [steps], _ => true, (_, _, _, _) => throw new IOException(),
            () => true, default, true);
        Check(failed.Single() is { State: HealthReadState.Failed, Value: null } &&
            cache.CheckedAt(other, plan, [steps]) == null && (await Read(other, [steps], 7)).Single().Value?.Number == 7,
            "a failed manual refresh cannot silently reuse a prior success or suppress retries");
        var stale = await cache.ReadAsync(day, plan, [steps], _ => true,
            (_, _, _, _) => Task.FromResult<HealthValue?>(new(12, [Garmin])), () => false, default);
        Check(stale.Length == 0 && cache.CheckedAt(day, plan, [steps]) == null, "leaving the page invalidates in-flight data");

        var absent = new HealthRead(HealthMeasureInfo.Sleep, HealthReadState.Empty);
        var status = HealthConnectSummary.SyncStatus([denied[0], denied[1], absent, failed[0]], checkedAt);
        Check(status.Contains("1 of 3") && status.Contains("1 without data") && status.Contains("1 failed") &&
            HealthConnectSummary.SyncStatus(failed, null) == "Refresh unsuccessful",
            "sync results separate readings, missing measurements, failures and access off");
        var stalled = await HealthDiagnostics.InspectAsync(DateOnly.FromDateTime(day.Start.Date), TimeZoneInfo.Utc,
            null, i => i == steps, (_, _, _, _) => throw new InvalidOperationException("Read after deadline"),
            default, timeBudget: TimeSpan.Zero);
        Check(stalled.Single(x => x.Reading.Info == steps).Reading.State == HealthReadState.Failed &&
            stalled.Where(x => x.Reading.Info != steps).All(x => x.Reading.State == HealthReadState.NoPermission),
            "a timeout cannot masquerade as an empty history or a permission denial");
        Console.WriteLine("v0.7.366 Health Connect passed for duplicate requests, overlapping syncs, revocation, retry and missing readings.");
    }

    private static async Task CheckHistoryAsync(HealthDay spring)
    {
        var today = DateOnly.FromDateTime(spring.Start.Date);
        var steps = HealthMeasureInfo.ChartTypes.Single(i => i.Metric == HealthMeasure.Steps);
        var dates = new List<DateOnly>();
        async Task<HealthRead[]> Read(DateOnly day, HealthMeasureInfo[] types, CancellationToken token)
        {
            dates.Add(day);
            Check(types.SequenceEqual([steps]), "chart requests only the selected metric");
            return await HealthConnectSummary.ReadAsync(HealthDay.For(day, TimeZoneInfo.Utc), Garmin.Id,
                i => i == steps, (_, _, _, _) => Task.FromResult<HealthValue?>((today.DayNumber - day.DayNumber) switch
                {
                    0 => new(400, [Garmin]),
                    1 => new(0, [Garmin]),
                    2 => throw new IOException(),
                    _ => null
                }), token, types);
        }
        var series = await ConnectedSeries.LoadAsync(today.AddDays(1), today, steps, Read, default);
        Check(series.Days.Length == 7 && series.Count == 2 && series.Average == 200 &&
            series.Days[^1].Reading == null && dates.Count == 6 && dates.Last() == today &&
            series.Days[^2].Detail.Contains("Garmin Connect") && series.Days[^4].Reading?.State == HealthReadState.Failed,
            "use measured zero, exclude missing, future and failed days");
        dates.Clear();
        var distant = await ConnectedSeries.LoadAsync(today.AddDays(-27), today, steps, Read, default);
        Check(distant.Average == null && dates.SequenceEqual([today.AddDays(-27)]), "bounded 28-day reads");
        using var stop = new CancellationTokenSource();
        dates.Clear();
        try
        {
            await ConnectedSeries.LoadAsync(today, today, steps, async (date, types, token) =>
            {
                var result = await Read(date, types, token);
                stop.Cancel();
                return result;
            }, stop.Token);
            throw new InvalidOperationException("An obsolete chart must not finish loading.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Check(dates.Count == 1, "switching weeks stops subsequent reads");
        int requested = 0;
        var revoked = await ConnectedSeries.LoadAsync(today, today, steps, (_, _, _) =>
            Task.FromResult<HealthRead[]>([++requested == 1 ? new(steps, HealthReadState.Available, new(8, [Garmin]))
                : new(steps, HealthReadState.NoPermission)]), default);
        Check(requested == 2 && revoked.Count == 0 && revoked.Average == null &&
            revoked.Days.All(d => d.Reading?.State == HealthReadState.NoPermission),
            "a lost permission clears the whole week's values and skips remaining reads");
        requested = 0;
        var slow = new TaskCompletionSource<HealthRead[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = await ConnectedSeries.LoadAsync(today, today, steps, (_, _, _) => ++requested == 1
            ? Task.FromResult<HealthRead[]>([new(steps, HealthReadState.Available, new(4, [Garmin]))]) : slow.Task,
            default, TimeSpan.FromMilliseconds(250)).WaitAsync(TimeSpan.FromSeconds(5));
        slow.SetResult([new(steps, HealthReadState.Available, new(9, [Garmin]))]);
        Check(requested == 2 && delayed.Count == 1 && delayed.Average == 4 &&
            delayed.Days.Skip(1).All(d => d.Reading?.State == HealthReadState.Failed),
            "one slow response ends the week request without losing earlier results or creating zeroes");
        var energy = series with { Metric = HealthMeasure.ActiveEnergy };
        Check(energy.Unit == "kcal" && energy.Display(170000) == 170, "daily energy uses kcal");
        var shortWalk = series with { Metric = HealthMeasure.Distance };
        Check(shortWalk.Unit == "m" && shortWalk.Display(400) == 400, "metres on short days");
        var distance = shortWalk with { Days = [new(today, new(HealthMeasureInfo.Activity[1],
            HealthReadState.Available, new(1720, [Garmin])))] };
        Check(distance.Unit == "km" && distance.Display(1720) == 1.72 && distance.Display(null) == null, "consistent distance scale");
    }

    private static void CheckWeight(TimeZoneInfo zone, HealthDay spring)
    {
        var date = DateOnly.FromDateTime(spring.Start.Date);
        var value = new HealthValue(72500, [Garmin], spring.End.AddSeconds(-1));
        var row = new HealthRead(HealthMeasureInfo.Weight, HealthReadState.Available, value);
        var weight = HealthConnectSummary.WeightFor(row, date, zone, WeightUnit.Pounds)!;
        Check(weight.Day == date && weight.Unit == WeightUnit.Pounds && Math.Abs(weight.AmountIn(WeightUnit.Kilograms) - 72.5) < 1e-10,
            "weight keeps local date and preferred unit");
        Check(HealthConnectSummary.SameWeight(row, row with { Value = value with { Origins = [Garmin] } }) &&
            !HealthConnectSummary.SameWeight(row, row with { Value = value with { Number = 71000 } }) &&
            !HealthConnectSummary.SameWeight(row, row with { Value = value with { Measured = spring.Start } }) &&
            !HealthConnectSummary.SameWeight(row, row with { Value = value with { Origins = [Samsung] } }),
            "reject changed weight, source or timestamp after preview");
        foreach (var invalid in new[] { value with { Measured = null }, value with { Measured = spring.End },
            value with { Measured = spring.Start.AddSeconds(-1) }, value with { Number = 0 }, value with { Origins = [] } })
            Check(HealthConnectSummary.WeightFor(row with { Value = invalid }, date, zone, WeightUnit.Pounds) == null,
                "skip invalid weights and dates");
        var folder = Directory.CreateTempSubdirectory("CalorieContext-connected-");
        try
        {
            var diary = new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite"));
            diary.SaveBodyProfile(new BodyProfile(), new BodyProfile(TargetKg: 70), null);
            var before = diary.ReadProfileSettings();
            Check(diary.TryImportWeight(weight) && !diary.TryImportWeight(weight) &&
                !diary.TryImportWeight(weight with { Amount = 145 }) && diary.ReadCheckInDay(date).Weight == weight,
                "insert once and never replace a saved check-in");
            var manual = new WeightCheckIn(date.AddDays(-1), 80, WeightUnit.Kilograms);
            diary.SaveWeight(manual);
            Check(!diary.TryImportWeight(weight with { Day = manual.Day }) && diary.ReadCheckInDay(manual.Day).Weight == manual &&
                diary.ReadProfileSettings().Targets == before.Targets && diary.ReadDay(date).Count == 0 &&
                diary.ReadBodyProfile().Settings.BaselineKg != null && diary.ReadBiometrics(date).For(BioMetric.Weight).Count() == 2,
                "manual check-in protected, no budget or food edits, normal biometrics and goal baseline");
            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder.FullName, DateTimeOffset.Now);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(prepared, folder.FullName, null);
            Check(restored.ReadCheckInDay(date).Weight == weight && !restored.TryImportWeight(weight), "backup and restore");
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
