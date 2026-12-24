namespace CalorieContext.Mobile;

internal enum HealthMeasure { Steps, Distance, ActiveEnergy, HeartRate, Sleep, Weight, BodyFat, RestingHeartRate, BloodPressure, BloodGlucose }

internal sealed record HealthMeasureInfo(HealthMeasure Metric, string Name)
{
    internal static readonly HealthMeasureInfo[] All =
    [
        new(HealthMeasure.Steps, "Steps"),
        new(HealthMeasure.Distance, "Distance"),
        new(HealthMeasure.ActiveEnergy, "Active calories"),
        new(HealthMeasure.HeartRate, "Avg. heart rate"),
        new(HealthMeasure.Sleep, "Sleep"),
        new(HealthMeasure.Weight, "Latest weight"),
        new(HealthMeasure.BodyFat, "Latest body fat"),
        new(HealthMeasure.RestingHeartRate, "Resting heart rate"),
        new(HealthMeasure.BloodPressure, "Blood pressure"),
        new(HealthMeasure.BloodGlucose, "Blood glucose")
    ];

    internal static readonly HealthMeasureInfo[] Vitals = All.Where(i => i.Metric is
        HealthMeasure.RestingHeartRate or HealthMeasure.BloodPressure or HealthMeasure.BloodGlucose).ToArray();
    internal static readonly HealthMeasureInfo[] Base = All.Except(Vitals).ToArray();
    internal static readonly HealthMeasureInfo[] Activity = All.Where(i =>
        i.Metric is HealthMeasure.Steps or HealthMeasure.Distance or HealthMeasure.ActiveEnergy).ToArray();
    internal static readonly HealthMeasureInfo[] Biometrics = All.Except(Activity).ToArray();
    internal static readonly HealthMeasureInfo[] Dashboard = [.. Activity, All.Single(i => i.Metric == HealthMeasure.Sleep)];
    internal static readonly HealthMeasureInfo[] ChartTypes = [.. Dashboard, All.Single(i => i.Metric == HealthMeasure.HeartRate), All.Single(i => i.Metric == HealthMeasure.RestingHeartRate)];
    internal static readonly HealthMeasureInfo Sleep = All.Single(i => i.Metric == HealthMeasure.Sleep);
    internal static readonly HealthMeasureInfo Weight = All.Single(i => i.Metric == HealthMeasure.Weight);
}

internal readonly record struct HealthDay(DateTimeOffset Start, DateTimeOffset End)
{
    // Resolve both midnights separately. Days can have 23 or 25 hours.
    internal static HealthDay For(DateOnly date, TimeZoneInfo zone)
    {
        DateTimeOffset Midnight(DateOnly day)
        {
            var time = day.ToDateTime(TimeOnly.MinValue);
            while (zone.IsInvalidTime(time)) time = time.AddMinutes(1);
            return new(time, zone.IsAmbiguousTime(time) ? zone.GetAmbiguousTimeOffsets(time).Max() : zone.GetUtcOffset(time));
        }
        return new(Midnight(date), Midnight(date.AddDays(1)));
    }
}

// The provider owns the records. Weights and workouts require explicit confirmation before they become check-ins.
internal sealed record HealthValue(double Number, HealthSource[] Origins, DateTimeOffset? Measured = null, double? Diastolic = null)
{
    internal string Sources => string.Join(" · ", Origins.Select(o => o.Name).Distinct().Order().DefaultIfEmpty("Source unavailable"));

    // Providers supply metres, small calories, milliseconds and grams.
    internal string Format(HealthMeasure metric, WeightUnit unit) => metric switch
    {
        HealthMeasure.Steps => $"{Number:N0}",
        HealthMeasure.Distance => Number < 1000 ? $"{Number:N0} m" : $"{Number / 1000:N2} km",
        HealthMeasure.ActiveEnergy => $"{Number / 1000:N0} kcal",
        HealthMeasure.HeartRate or HealthMeasure.RestingHeartRate => $"{Number:N0} bpm",
        HealthMeasure.BloodPressure => Diastolic == null ? "—" : $"{Number:0.#}/{Diastolic:0.#} mmHg",
        HealthMeasure.BloodGlucose => $"{Number:0.##} mmol/L",
        HealthMeasure.Sleep => Duration(TimeSpan.FromMilliseconds(Number)),
        HealthMeasure.Weight => new WeightCheckIn(default, Number / 1000, WeightUnit.Kilograms).Format(unit),
        HealthMeasure.BodyFat => $"{Number:0.##}%",
        _ => throw new ArgumentOutOfRangeException(nameof(metric))
    };

    internal static string Duration(TimeSpan time)
    {
        int minutes = (int)Math.Round(time.TotalMinutes);
        return minutes == 0 && time > TimeSpan.Zero ? "<1 min" : $"{minutes / 60} h {minutes % 60:00} min";
    }
}

internal enum HealthReadState { NoPermission, Empty, Available, Failed }

internal sealed record HealthRead(HealthMeasureInfo Info, HealthReadState State, HealthValue? Value = null);

// One window, UI context only. Each pending read owns its slots until a newer
// read replaces them. A late native response cannot undo a refresh or revocation.
internal sealed class HealthReadCache
{
    private readonly record struct Key(HealthDay Day, HealthMeasure Metric, string? Source);
    private sealed record Entry(HealthRead? Row = null, long At = 0, DateTime? Checked = null);
    private readonly Dictionary<Key, Entry> entries = new();

    internal void Clear() => entries.Clear();

    internal void Revoke(HealthMeasure metric)
    {
        foreach (var key in entries.Keys.Where(k => k.Metric == metric).ToArray()) entries.Remove(key);
    }

    internal DateTime? CheckedAt(HealthDay day, HealthSourcePlan plan, HealthMeasureInfo[] types) =>
        types.Select(i => entries.GetValueOrDefault(new(day, i.Metric, plan.Id(i.Metric)))?.Checked).Min();

    internal async Task<HealthRead[]> ReadAsync(HealthDay day, HealthSourcePlan plan, HealthMeasureInfo[] types,
        Func<HealthMeasureInfo, bool> allowed,
        Func<HealthMeasure, HealthDay, string?, CancellationToken, Task<HealthValue?>> read,
        Func<bool> current, CancellationToken token, bool force = false)
    {
        token.ThrowIfCancellationRequested();
        Key KeyFor(HealthMeasureInfo info) => new(day, info.Metric, plan.Id(info.Metric));
        var requested = types.DistinctBy(i => i.Metric).ToArray();
        var pending = new Entry();
        var missing = new List<HealthMeasureInfo>();
        var started = Environment.TickCount64;
        foreach (var info in requested)
        {
            var key = KeyFor(info);
            if (!allowed(info)) { Revoke(info.Metric); continue; }
            if (!force && entries.TryGetValue(key, out var item) && item.Row != null && started - item.At < 60_000)
                continue;
            entries[key] = pending;
            missing.Add(info);
        }

        try
        {
            var fresh = await HealthConnectSummary.ReadAsync(day, plan.Default, allowed, read, token, missing, plan);
            token.ThrowIfCancellationRequested();
            if (!current()) return [];
            var results = new List<HealthRead>(requested.Length);
            var checkedAt = DateTime.Now;
            foreach (var info in requested)
            {
                var key = KeyFor(info);
                var cached = entries.GetValueOrDefault(key);
                var row = ReferenceEquals(cached, pending) ? fresh.FirstOrDefault(r => r.Info == info) : cached?.Row;
                if (!allowed(info) || row?.State == HealthReadState.NoPermission)
                {
                    Revoke(info.Metric);
                    row = new(info, HealthReadState.NoPermission);
                }
                else if (ReferenceEquals(cached, pending) && row?.State is HealthReadState.Available or HealthReadState.Empty)
                    entries[key] = new(row, Environment.TickCount64, checkedAt);
                results.Add(row ?? new(info, HealthReadState.Failed));
            }
            return results.ToArray();
        }
        finally
        {
            // Neither a failure nor a cancelled request is a usable cache entry.
            foreach (var info in missing)
            {
                var key = KeyFor(info);
                if (ReferenceEquals(entries.GetValueOrDefault(key), pending)) entries.Remove(key);
            }
        }
    }
}

internal sealed record ConnectedDay(DateOnly Date, HealthRead? Reading)
{
    internal string Detail => Reading switch
    {
        { State: HealthReadState.Available, Value: { } value } =>
            $"{value.Format(Reading.Info.Metric, WeightUnit.Kilograms)} · {value.Sources}",
        { State: HealthReadState.Failed } => "Reading unavailable",
        { State: HealthReadState.NoPermission } => "Access off",
        null => "Outside the connected date range",
        _ => "No reading"
    };
}

internal sealed record ConnectedSeries(HealthMeasure Metric, ConnectedDay[] Days)
{
    internal int Count => Days.Count(d => d.Reading?.Value != null);
    internal double? Average => Days.Average(d => d.Reading?.Value?.Number);
    internal string Unit => Metric switch
    {
        HealthMeasure.Steps => "steps",
        HealthMeasure.Distance => Days.Any(d => d.Reading?.Value?.Number >= 1000) ? "km" : "m",
        HealthMeasure.ActiveEnergy => "kcal",
        HealthMeasure.HeartRate or HealthMeasure.RestingHeartRate => "bpm",
        HealthMeasure.Sleep => "h",
        _ => throw new ArgumentOutOfRangeException(nameof(Metric))
    };
    internal double? Display(double? number) => Metric == HealthMeasure.Sleep ? number / 3600000 :
        Unit is "km" or "kcal" ? number / 1000 : number;

    internal string GoalSummary(ActivityGoalHistory history) =>
        history.Summary(Metric, Days.Select(d => (d.Date, d.Reading?.Value?.Number)));

    internal static async Task<ConnectedSeries> LoadAsync(DateOnly end, DateOnly today, HealthMeasureInfo info,
        Func<DateOnly, HealthMeasureInfo[], CancellationToken, Task<HealthRead[]>> read, CancellationToken token,
        TimeSpan? timeBudget = null)
    {
        // A chart gets one deadline, even if the first slow native request never completes.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(timeBudget ?? HealthConnectSummary.ReadBudget);
        bool revoked = false;
        var days = new ConnectedDay[DiaryWeek.DaysInWeek];
        for (int i = 0; i < days.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var date = DiaryWeek.FirstDay(end).AddDays(i);
            HealthRead? item = null;
            if (HealthConnectSummary.InRange(date, today))
            {
                if (!revoked && !budget.IsCancellationRequested)
                {
                    try
                    {
                        var rows = await read(date, [info], budget.Token).WaitAsync(budget.Token);
                        item = rows.FirstOrDefault(row => row.Info == info);
                        revoked = item?.State == HealthReadState.NoPermission;
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested && budget.IsCancellationRequested) { }
                }
                item ??= new(info, HealthReadState.Failed);
            }
            days[i] = new(date, item);
        }
        token.ThrowIfCancellationRequested();
        if (revoked)
            for (int i = 0; i < days.Length; i++)
                if (days[i].Reading != null) days[i] = new(days[i].Date, new(info, HealthReadState.NoPermission));
        return new(info.Metric, days);
    }
}

internal static class HealthConnectSummary
{
    internal const int HistoryDays = 28;
    internal static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(18);
    internal static string SyncStatus(HealthRead[] rows, DateTime? checkedAt)
    {
        int values = rows.Count(r => r.State == HealthReadState.Available);
        int shared = rows.Count(r => r.State != HealthReadState.NoPermission);
        int missing = rows.Count(r => r.State == HealthReadState.Empty);
        int failed = rows.Count(r => r.State == HealthReadState.Failed);
        if (shared == 0) return "Access off";
        if (failed == shared) return "Refresh unsuccessful";
        var status = $"{values} of {shared} allowed measurements received";
        if (checkedAt.HasValue) status = $"Checked {checkedAt:t} · {status}";
        if (missing > 0) status += $" · {missing} without data";
        if (failed > 0) status += $" · {failed} failed";
        return status;
    }
    internal static bool InRange(DateOnly date, DateOnly today) =>
        today.DayNumber - date.DayNumber is >= 0 and < HistoryDays;

    internal static WeightCheckIn? WeightFor(HealthRead row, DateOnly date, TimeZoneInfo zone, WeightUnit unit)
    {
        if (row is not { State: HealthReadState.Available, Info.Metric: HealthMeasure.Weight,
                Value: { Measured: { } time, Origins: [var source] } value } || string.IsNullOrWhiteSpace(source.Id))
            return null;
        var window = HealthDay.For(date, zone);
        if (time < window.Start || time >= window.End) return null;
        var kg = new WeightCheckIn(date, value.Number / 1000, WeightUnit.Kilograms);
        double amount = kg.AmountIn(unit);
        return WeightCheckIn.IsValidAmount(amount, unit) ? new(date, amount, unit) : null;
    }

    internal static bool SameWeight(HealthRead original, HealthRead current) =>
        original is { Info.Metric: HealthMeasure.Weight, State: HealthReadState.Available, Value: { } before } &&
        current is { Info.Metric: HealthMeasure.Weight, State: HealthReadState.Available, Value: { } after } &&
        before.Number == after.Number && before.Measured == after.Measured &&
        before.Origins.Select(o => o.Id).SequenceEqual(after.Origins.Select(o => o.Id));

    internal static async Task<HealthRead[]> ReadAsync(HealthDay day, string? sourceId,
        Func<HealthMeasureInfo, bool> allowed,
        Func<HealthMeasure, HealthDay, string?, CancellationToken, Task<HealthValue?>> read,
        CancellationToken token, IReadOnlyList<HealthMeasureInfo>? metrics = null, HealthSourcePlan? plan = null,
        TimeSpan? timeBudget = null)
    {
        // Limit the whole batch. A slow or non-cooperative provider should not
        // multiply its per-request timeout by every measurement on the page.
        using var batch = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (timeBudget <= TimeSpan.Zero) batch.Cancel();
        else batch.CancelAfter(timeBudget ?? ReadBudget);
        var results = new List<HealthRead>();
        foreach (var info in (metrics ?? HealthMeasureInfo.All).DistinctBy(t => t.Metric))
        {
            token.ThrowIfCancellationRequested();
            if (!allowed(info))
            {
                results.Add(new(info, HealthReadState.NoPermission));
                continue;
            }

            try
            {
                var selected = plan == null ? sourceId : plan.Id(info.Metric);
                batch.Token.ThrowIfCancellationRequested();
                var value = await read(info.Metric, day, selected, batch.Token).WaitAsync(batch.Token).ConfigureAwait(false);
                // A filtered reading must be attributable to the selected source alone.
                if (value is not null && (!double.IsFinite(value.Number) || value.Number < 0 ||
                    info.Metric == HealthMeasure.Weight && value.Number == 0 ||
                    info.Metric == HealthMeasure.BodyFat && value.Number > 100 ||
                    info.Metric == HealthMeasure.Sleep && value.Number > TimeSpan.MaxValue.TotalMilliseconds ||
                    info.Metric == HealthMeasure.BloodPressure && (value.Diastolic is not double lower || !double.IsFinite(lower) || lower < 0) ||
                    HealthMeasureInfo.Vitals.Contains(info) && (value.Measured is not { } time || time < day.Start ||
                        time >= day.End || value.Origins.Length != 1 || string.IsNullOrWhiteSpace(value.Origins[0].Id)) ||
                    selected != null && (value.Origins.Length == 0 || value.Origins.Any(o => o.Id != selected))))
                    results.Add(new(info, HealthReadState.Failed));
                else
                {
                    if (value is { Origins.Length: > 1 })
                        value = value with { Origins = value.Origins.DistinctBy(o => o.Id).ToArray() };
                    results.Add(new(info, value is null ? HealthReadState.Empty : HealthReadState.Available, value));
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                results.Add(new(info, HealthReadState.Failed));
            }
            catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException)
            {
                results.Add(new(info, HealthReadState.Failed));
            }
        }
        token.ThrowIfCancellationRequested();
        // Access may have changed while the requests were in flight.
        return results.Select(row => allowed(row.Info) ? row : new HealthRead(row.Info, HealthReadState.NoPermission)).ToArray();
    }
}
