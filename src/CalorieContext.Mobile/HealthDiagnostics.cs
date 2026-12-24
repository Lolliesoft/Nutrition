namespace CalorieContext.Mobile;

internal sealed record ConnectionReading(HealthRead Reading, DateOnly? Day)
{
    internal string Explanation(DateOnly today, TimeZoneInfo zone)
    {
        var info = Reading.Info;
        if (Reading.State == HealthReadState.NoPermission) return "Access off · Choose Manage to review permissions.";
        if (Reading.State == HealthReadState.Failed) return "Read failed · Check access and retry.";
        if (Day == null || Reading.Value is not { } value)
            return "No reading shared in 28 days." + (HealthMeasureInfo.Dashboard.Contains(info) ? " Check source priority." : "");
        string stamp = Day == today ? "Today" : Day.Value.ToString("MMM d");
        stamp += value.Measured is { } time ? $" · {TimeZoneInfo.ConvertTime(time, zone):t}" : " · Daily result";
        return $"{stamp} · {value.Sources}";
    }
}

internal static class HealthDiagnostics
{
    // A daily total is not a timestamp. Narrow historical aggregates to one local
    // day before displaying them, without making 28 calls per missing measure.
    internal static async Task<ConnectionReading[]> InspectAsync(DateOnly today, TimeZoneInfo zone, string? source,
        Func<HealthMeasureInfo, bool> allowed,
        Func<HealthMeasure, HealthDay, string?, CancellationToken, Task<HealthValue?>> read, CancellationToken token,
        Action<int>? progress = null, HealthSourcePlan? plan = null, TimeSpan? timeBudget = null)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var result = new List<ConnectionReading>();
        foreach (var info in HealthMeasureInfo.All)
        {
            token.ThrowIfCancellationRequested();
            var item = await LatestAsync(info);
            token.ThrowIfCancellationRequested();
            result.Add(item);
            progress?.Invoke(result.Count);
        }
        token.ThrowIfCancellationRequested();
        return result.Select(item => allowed(item.Reading.Info) ? item :
            new ConnectionReading(new(item.Reading.Info, HealthReadState.NoPermission), null)).ToArray();

        async Task<ConnectionReading> LatestAsync(HealthMeasureInfo info)
        {
            async Task<HealthRead> Read(DateOnly start, DateOnly end)
            {
                token.ThrowIfCancellationRequested();
                var window = new HealthDay(HealthDay.For(start, zone).Start, HealthDay.For(end, zone).End);
                return (await HealthConnectSummary.ReadAsync(window, source, allowed, read, token, [info], plan,
                    (timeBudget ?? HealthConnectSummary.ReadBudget) - elapsed.Elapsed)).Single();
            }

            DateOnly first = today.AddDays(1 - HealthConnectSummary.HistoryDays);
            DateOnly last = today;
            var row = await Read(today, today);
            if (row.State == HealthReadState.Empty)
            {
                last = today.AddDays(-1);
                row = await Read(first, last);
                if (row.State == HealthReadState.Available && row.Value?.Measured == null)
                {
                    while (first < last)
                    {
                        var mid = first.AddDays((last.DayNumber - first.DayNumber + 1) / 2);
                        var upper = await Read(mid, last);
                        if (upper.State == HealthReadState.Available) first = mid;
                        else if (upper.State == HealthReadState.Empty) last = mid.AddDays(-1);
                        else return new(upper, null);
                    }
                    row = await Read(last, last);
                }
            }
            if (row.State != HealthReadState.Available || row.Value == null) return new(row, null);
            if (row.Value.Measured is { } measured)
            {
                var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(measured, zone).DateTime);
                if (date < first || date > last) return new(new(info, HealthReadState.Failed), null);
                return new(row, date);
            }
            return new(row, last);
        }
    }
}
