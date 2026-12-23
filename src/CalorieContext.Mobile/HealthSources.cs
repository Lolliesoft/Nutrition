namespace CalorieContext.Mobile;

// Identity is the provider's stable key. Labels can be localized, shared by two apps or renamed.
internal sealed record HealthSource(string Id, string Name)
{
    internal const string Garmin = "com.garmin.android.apps.connectmobile";

    // Android can hide a writer's application label even when Health Connect exposes its readings.
    internal static HealthSource AndroidOrigin(string id, Func<string, string> other) => new(id, id switch
    {
        Garmin => "Garmin Connect",
        "com.sec.android.app.shealth" => "Samsung Health",
        "com.fitbit.FitbitMobile" => "Google Health (Fitbit)",
        "com.google.android.apps.fitness" => "Google Fit",
        "android" => "Android phone",
        _ when id.StartsWith("com.android.healthconnect.phone.", StringComparison.Ordinal) => "Android phone",
        _ => other(id)
    });
}
// Missing choices inherit the default. An explicit null uses Health Connect's combined sources.
internal sealed record HealthSourcePlan(string? Default, IReadOnlyDictionary<HealthMeasure, string?> Overrides)
{
    internal string? Id(HealthMeasure metric) => Overrides.TryGetValue(metric, out var id) ? id : Default;
}

internal sealed record HealthSourceBatch(HealthSource[] Sources, bool Incomplete = false);

internal interface IHealthDataProvider
{
    string Name { get; }
    string Privacy { get; }
    string UnavailableMessage { get; }
    bool Available { get; }
    bool Allowed(HealthMeasureInfo info);
    Task RequestAsync();
    Task RequestVitalsAsync() => Task.CompletedTask;
    Task<SleepBatch> ReadNightsAsync(HealthDay window, string? sourceId, CancellationToken token) =>
        throw new IOException("Sleep sessions are unavailable.");
    bool CanReadWorkouts { get; }
    Task RequestWorkoutsAsync();
    Task<WorkoutBatch> ReadWorkoutsAsync(HealthDay day, CancellationToken token);
    bool Manage();
    HealthSource Resolve(string id);
    Task<HealthValue?> ReadAsync(HealthMeasure metric, HealthDay day, string? sourceId, CancellationToken token);
    Task<HealthSourceBatch> FindSourcesAsync(HealthMeasure metric, HealthDay range, CancellationToken token);
}

internal sealed record HealthSourceOption(HealthSource Source, HealthMeasureInfo[] Types);

internal sealed record SourceActivity(HealthSource Source, HealthRead[] Readings)
{
    // A comparison is a preview only. Zero is a result, an absent value is not.
    internal HealthMeasure[] Changes(HealthSourcePlan plan, Func<HealthMeasureInfo, bool> allowed) =>
        Readings.Where(r => r is { State: HealthReadState.Available, Value.Origins: [var app] }
                && app.Id == Source.Id && HealthMeasureInfo.Activity.Contains(r.Info)
                && plan.Id(r.Info.Metric) != Source.Id && allowed(r.Info))
            .Select(r => r.Info.Metric).ToArray();
}

internal sealed record HealthSources(HealthSourceOption[] Options, bool Incomplete)
{
    internal const string All = "All sources";

    // Never use a device-specific package suffix to distinguish similarly named sources.
    internal string DisplayName(HealthSource source)
    {
        var matches = Options.Where(o => o.Source.Name == source.Name).ToArray();
        int index = Array.FindIndex(matches, o => o.Source.Id == source.Id);
        if (matches.Length == 1 && index == 0 && source.Name != All) return source.Name;
        return index < 0 ? $"{source.Name} (saved)" : $"{source.Name} ({index + 1})";
    }

    internal bool HasActivity(Func<HealthMeasureInfo, bool> allowed) =>
        Options.Any(o => o.Types.Any(t => HealthMeasureInfo.Activity.Contains(t) && allowed(t)));

    // Compare only observed activity sources, on demand. Each total is an independent
    // filtered Health Connect result. Never sum overlapping apps or populate the diary cache.
    internal async Task<SourceActivity[]> CompareActivityAsync(HealthDay day, Func<HealthMeasureInfo, bool> allowed,
        Func<HealthMeasure, HealthDay, string?, CancellationToken, Task<HealthValue?>> read, CancellationToken token,
        TimeSpan? timeBudget = null)
    {
        token.ThrowIfCancellationRequested();
        var results = new List<SourceActivity>();
        var budget = timeBudget ?? TimeSpan.FromSeconds(16);
        var start = System.Diagnostics.Stopwatch.StartNew();
        foreach (var app in Options)
        {
            var types = HealthMeasureInfo.Activity.Where(t => app.Types.Contains(t) && allowed(t)).ToArray();
            if (types.Length == 0) continue;
            var remaining = budget - start.Elapsed;
            var rows = remaining <= TimeSpan.Zero
                ? types.Select(t => new HealthRead(t, HealthReadState.Failed)).ToArray()
                : await HealthConnectSummary.ReadAsync(day, app.Source.Id, allowed, read, token, types,
                    timeBudget: remaining < TimeSpan.FromSeconds(6) ? remaining : TimeSpan.FromSeconds(6));
            results.Add(new(app.Source, rows));
        }
        token.ThrowIfCancellationRequested();
        // An earlier app may lose access while a later one is still responding.
        return results.Select(r => r with { Readings = r.Readings.Where(x => allowed(x.Info)).ToArray() })
            .Where(r => r.Readings.Length > 0).ToArray();
    }

    // Discovery covers recent days. It cannot prove that another app has data
    // on the selected date, and it must never override a saved source choice.
    internal string? MissingHint(IEnumerable<HealthRead> displayed, HealthSourcePlan plan)
    {
        foreach (var row in displayed)
        {
            if (row.State != HealthReadState.Empty || plan.Id(row.Info.Metric) is not { } selected) continue;
            var alternate = Options.FirstOrDefault(o => o.Source.Id != selected && o.Types.Contains(row.Info));
            if (alternate != null)
                return $"{DisplayName(alternate.Source)} recently supplied {row.Info.Name}. Check Sources by measurement to change apps.";
        }
        return null;
    }

    // Prepare a draft only for measures this app supplies and the user has allowed.
    internal HealthMeasure[] Supported(string source, Func<HealthMeasureInfo, bool> allowed) =>
        Options.Where(o => o.Source.Id == source).SelectMany(o => o.Types)
            .Where(allowed).Select(info => info.Metric).Distinct().ToArray();

    // An explicit choice takes precedence. Earlier releases implicitly selected one app on first grant.
    internal static string InitialSelection(bool? legacyOnly, bool alreadyConnected, string legacyId) =>
        (legacyOnly ?? alreadyConnected) ? legacyId : "";

    // A day's aggregate can hide lower-priority apps and a latest measurement can hide an earlier one.
    // Include contributors from both the displayed results and the provider's recent source search.
    internal static async Task<HealthSources> DiscoverAsync(HealthDay range, IReadOnlyList<HealthRead> displayed,
        Func<HealthMeasureInfo, bool> allowed,
        Func<HealthMeasure, HealthDay, CancellationToken, Task<HealthSourceBatch>> find,
        CancellationToken token, TimeSpan? timeBudget = null)
    {
        // Discovery supplements the day's readings. Bound the entire scan, even for
        // providers that keep a native request alive after cancellation.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(timeBudget ?? TimeSpan.FromSeconds(8));
        var matches = new List<(HealthMeasureInfo Info, HealthSource Source)>();
        bool incomplete = false;
        foreach (var info in HealthMeasureInfo.All)
        {
            token.ThrowIfCancellationRequested();
            if (!allowed(info)) continue;
            var current = displayed.FirstOrDefault(r => r.Info == info)?.Value;
            if (current != null) matches.AddRange(current.Origins.Select(o => (info, o)));
            if (budget.IsCancellationRequested)
            {
                incomplete = true;
                continue;
            }
            try
            {
                var batch = await find(info.Metric, range, budget.Token).WaitAsync(budget.Token).ConfigureAwait(false);
                incomplete |= batch.Incomplete;
                matches.AddRange(batch.Sources.Select(o => (info, o)));
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                incomplete = true;
            }
            catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
            {
                incomplete = true;
            }
        }
        token.ThrowIfCancellationRequested();
        var options = matches.Where(m => !string.IsNullOrWhiteSpace(m.Source.Id) && allowed(m.Info))
            .GroupBy(m => m.Source.Id, StringComparer.Ordinal)
            .Select(g => new HealthSourceOption(g.First().Source, g.Select(m => m.Info).Distinct().ToArray()))
            .OrderBy(o => o.Source.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(o => o.Source.Id, StringComparer.Ordinal).ToArray();
        return new(options, incomplete);
    }
}
