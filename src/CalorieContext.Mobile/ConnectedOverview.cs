namespace CalorieContext.Mobile;

// These results live only while Health is visible. No diary entries, goals or imports are involved.
internal sealed record ConnectedTile(HealthRead Reading, DateOnly ChartDay, bool Partial)
{
    internal string Detail(TimeZoneInfo zone)
    {
        if (Reading.State == HealthReadState.NoPermission) return "Access off";
        if (Reading.State == HealthReadState.Failed) return "Read failed";
        if (Reading.Value is not { } value)
            return Reading.Info.Metric switch
            {
                HealthMeasure.Weight => "No recent weight",
                HealthMeasure.Sleep => Partial ? "Incomplete data" : "No completed session",
                _ => "No data for this day"
            };

        string result = value.Sources;
        if (value.Measured is { } timestamp)
        {
            var local = TimeZoneInfo.ConvertTime(timestamp, zone);
            result += Reading.Info.Metric switch
            {
                HealthMeasure.Weight => $" · {local:MMM d} {local:t}",
                HealthMeasure.Sleep => $" · Woke {local:t}",
                _ => $" · {local:t}"
            };
        }
        return Partial ? result + " · Partial" : result;
    }
}

internal static class ConnectedOverview
{
    internal static readonly HealthMeasureInfo[] Choices = [..HealthMeasureInfo.ChartTypes, HealthMeasureInfo.Weight];

    internal static bool ValidSelection(HealthMeasure[]? metrics) =>
        metrics != null && metrics.Length <= Choices.Length && metrics.Distinct().Count() == metrics.Length &&
        metrics.All(metric => Choices.Any(info => info.Metric == metric));

    internal static HealthMeasureInfo Info(HealthMeasure metric) => Choices.Single(info => info.Metric == metric);

    internal static async Task<ConnectedTile[]> ReadAsync(DateOnly day, DateTimeOffset now, TimeZoneInfo zone,
        string? source, HealthMeasure[] metrics, IHealthDataProvider provider, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        if (!ValidSelection(metrics) || !HealthConnectSummary.InRange(day, today) || !provider.Available)
            return [];

        bool partial = false;
        var window = HealthDay.For(day, zone);
        var rows = await HealthConnectSummary.ReadAsync(window, source, provider.Allowed, Read, token,
            metrics.Select(Info).ToArray());
        token.ThrowIfCancellationRequested();
        if (!provider.Available) return [];
        return rows.Select(row =>
        {
            if (!provider.Allowed(row.Info))
                return new ConnectedTile(new(row.Info, HealthReadState.NoPermission), day, false);
            var chartDay = row.Info.Metric == HealthMeasure.Weight && row.Value?.Measured is { } measured
                ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(measured, zone).DateTime) : day;
            return new ConnectedTile(row, chartDay, row.Info.Metric == HealthMeasure.Sleep && partial);
        }).ToArray();

        async Task<HealthValue?> Read(HealthMeasure metric, HealthDay range, string? id, CancellationToken ct)
        {
            try
            {
                if (metric == HealthMeasure.Sleep)
                {
                    // Match Sleep insights: count the main completed session by wake date, not a midnight slice.
                    var overnight = new HealthDay(HealthDay.For(day.AddDays(-1), zone).Start, range.End);
                    var batch = await provider.ReadNightsAsync(overnight, id, ct);
                    ct.ThrowIfCancellationRequested();
                    partial = batch.Partial;
                    var night = SleepInsights.Create(batch.Sessions, day, day, now, zone, id).Nights.SingleOrDefault();
                    return night == null ? null : new(night.Session.Duration.TotalMilliseconds,
                        [night.Session.Source], night.Session.End);
                }
                if (metric == HealthMeasure.Weight)
                {
                    // The provider returns the newest point in this range. Never use a later weigh-in for a past date.
                    var first = today.AddDays(1 - HealthConnectSummary.HistoryDays);
                    range = new(HealthDay.For(first, zone).Start, range.End);
                }
                var value = await provider.ReadAsync(metric, range, id, ct);
                if (value == null) return null;
                if (value.Measured > now || metric == HealthMeasure.Weight &&
                    (value.Measured is not { } stamp || stamp < range.Start || stamp >= range.End ||
                     value.Origins.Length != 1 || string.IsNullOrWhiteSpace(value.Origins[0].Id) || value.Number <= 0))
                    throw new IOException("Invalid connected reading.");
                return value;
            }
            catch (UnauthorizedAccessException ex) { throw new IOException("Access changed.", ex); }
        }
    }
}
