namespace CalorieContext.Mobile;

// These results live only while Health is visible. Displaying them never changes the diary or goals.
internal sealed record ConnectedTile(HealthRead Reading, DateOnly ChartDay, bool Partial)
{
    internal ConnectedDay[] Days { get; init; } = [];

    internal double? GoalProgress(ActivityGoals goals) =>
        !Partial && Reading.Value is { } value && goals.Goal(Reading.Info.Metric) is double goal && goal > 0
            ? Math.Clamp(value.Number / goal, 0, 1) : null;

    internal string? Change(WeightUnit unit)
    {
        if (Days.Length < 2 || Partial || Days[^1].Reading?.Value is not { } current) return null;
        if (Days[^2].Reading?.Value is not { } previous)
            return Days[^2].Reading?.State == HealthReadState.Failed ? "Prior read failed" : "No prior reading";
        // All sources can return different contributors on consecutive days.
        if (current.Origins.Length == 0 || previous.Origins.Length == 0 ||
            current.Origins.Concat(previous.Origins).Any(o => string.IsNullOrWhiteSpace(o.Id)))
            return "Source unavailable";
        if (!current.Origins.Select(o => o.Id).ToHashSet(StringComparer.Ordinal).SetEquals(previous.Origins.Select(o => o.Id)))
            return "Source changed";

        var metric = Reading.Info.Metric;
        double delta = current.Number - previous.Number;
        if (metric == HealthMeasure.BloodPressure && previous.Diastolic is double low && current.Diastolic is double high)
        {
            static string Difference(double d) => Math.Round(d, 1).ToString("+0.#;−0.#;0");
            var pair = $"{Difference(delta)}/{Difference(high - low)}";
            return pair == "0/0" ? "No change" : $"{pair} mmHg";
        }
        if (delta == 0 || current.Format(metric, unit) == previous.Format(metric, unit)) return "No change";
        var amount = (current with { Number = Math.Abs(delta) }).Format(metric, unit);
        if (amount == (current with { Number = 0 }).Format(metric, unit)) return "No change";
        if (metric == HealthMeasure.BodyFat) amount = $"{Math.Abs(delta):0.##} pp";
        if (metric == HealthMeasure.Sleep && Math.Round(Math.Abs(delta) / 60000) is > 0 and < 60)
            amount = $"{Math.Round(Math.Abs(delta) / 60000):0} min";
        return (delta > 0 ? "+" : "−") + amount + (metric == HealthMeasure.Steps ? " steps" : "");
    }

    internal string Detail(TimeZoneInfo zone)
    {
        if (Reading.State == HealthReadState.NoPermission) return "Access off";
        if (Reading.State == HealthReadState.Failed) return "Read failed";
        if (Reading.Value is not { } value)
        {
            if (!Partial && Days.LastOrDefault(d => d.Reading?.Value != null) is { } last)
                return $"No reading · Last {last.Date:MMM d}";
            return Reading.Info.Metric switch
            {
                HealthMeasure.Weight => "No recent weight",
                HealthMeasure.Sleep => Partial ? "Incomplete data" : "No completed session",
                _ => "No data for this day"
            };
        }

        string result = value.Sources;
        if (value.Measured is { } timestamp)
        {
            var local = TimeZoneInfo.ConvertTime(timestamp, zone);
            result += Reading.Info.Metric switch
            {
                HealthMeasure.Weight when Days.Length > 0 && ChartDay < Days[^1].Date => $" · Last {local:MMM d} {local:t}",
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
    internal static readonly HealthMeasureInfo[] Choices = [..HealthMeasureInfo.ChartTypes, HealthMeasureInfo.Weight,
        ..HealthMeasureInfo.All.Where(i => i.Metric is HealthMeasure.BodyFat or HealthMeasure.BloodPressure or HealthMeasure.BloodGlucose)];

    internal static bool ValidSelection(HealthMeasure[]? metrics) =>
        metrics != null && metrics.Length <= Choices.Length && metrics.Distinct().Count() == metrics.Length &&
        metrics.All(metric => Choices.Any(info => info.Metric == metric));

    internal static HealthMeasureInfo Info(HealthMeasure metric) => Choices.Single(info => info.Metric == metric);

    internal static async Task<ConnectedTile[]> ReadAsync(DateOnly day, DateTimeOffset now, TimeZoneInfo zone,
        string? source, HealthMeasure[] metrics, IHealthDataProvider provider, CancellationToken token,
        bool trends = false, bool changes = false, HealthSourcePlan? plan = null, TimeSpan? timeBudget = null)
    {
        token.ThrowIfCancellationRequested();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        if (!ValidSelection(metrics) || !HealthConnectSummary.InRange(day, today) || !provider.Available)
            return [];

        int count = trends ? DiaryWeek.DaysInWeek : changes ? 2 : 1;
        var earliest = today.AddDays(1 - HealthConnectSummary.HistoryDays);
        var first = day.AddDays(1 - count);
        var start = first < earliest ? earliest : first;
        var selected = metrics.Select(Info).ToArray();
        SleepInsights? sleep = null;
        HealthValue? latest = null;
        DateOnly? weighed = null;
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var current = await ReadDayAsync(day, selected);
        latest = current.FirstOrDefault(r => r.Info == HealthMeasureInfo.Weight)?.Value;
        weighed = latest?.Measured is { } stamp
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(stamp, zone).DateTime) : (DateOnly?)null;

        // Only a real weigh-in earns a chart point. Never carry the headline weight into a missing day.
        var days = new Dictionary<DateOnly, HealthRead[]>
        {
            [day] = current.Where(r => r.Info != HealthMeasureInfo.Weight || weighed == day).ToArray()
        };
        var allowed = current.Where(r => r.State is HealthReadState.Available or HealthReadState.Empty)
            .Select(r => r.Info).ToArray();
        for (var date = day.AddDays(-1); date >= start && allowed.Length > 0; date = date.AddDays(-1))
        {
            token.ThrowIfCancellationRequested();
            if (!provider.Available) return [];
            var earlier = allowed.Where(info => info != HealthMeasureInfo.Weight || date <= weighed).ToArray();
            days[date] = await ReadDayAsync(date, earlier);
        }

        token.ThrowIfCancellationRequested();
        if (!provider.Available) return [];
        return current.Select(row =>
        {
            if (!provider.Allowed(row.Info))
                return new ConnectedTile(new(row.Info, HealthReadState.NoPermission), day, false);
            var chartDay = row.Info == HealthMeasureInfo.Weight ? weighed ?? day : day;
            var history = Enumerable.Range(0, count).Select(i =>
            {
                var date = first.AddDays(i);
                return new ConnectedDay(date, days.GetValueOrDefault(date)?.FirstOrDefault(r => r.Info == row.Info));
            }).ToArray();
            return new ConnectedTile(row, chartDay, row.Info == HealthMeasureInfo.Sleep && sleep?.Partial == true)
                { Days = history };
        }).ToArray();

        Task<HealthRead[]> ReadDayAsync(DateOnly date, HealthMeasureInfo[] types)
        {
            return HealthConnectSummary.ReadAsync(HealthDay.For(date, zone), source, provider.Allowed, Read, token, types, plan,
                (timeBudget ?? HealthConnectSummary.ReadBudget) - elapsed.Elapsed);

            async Task<HealthValue?> Read(HealthMeasure metric, HealthDay range, string? id, CancellationToken ct)
            {
                try
                {
                    if (metric == HealthMeasure.Sleep)
                    {
                        // A single session query covers all requested nights, including the evening before the first.
                        sleep ??= await SleepInsights.ReadAsync(provider, start, day, now, zone, id, ct);
                        return sleep.Nights.SingleOrDefault(n => n.Day == date)?.Reading;
                    }
                    if (metric == HealthMeasure.Weight)
                    {
                        if (date == day) range = new(HealthDay.For(earliest, zone).Start, range.End);
                        else if (date == weighed) return latest;
                    }
                    var value = await provider.ReadAsync(metric, range, id, ct);
                    if (value == null) return null;
                    if (value.Measured > now || metric == HealthMeasure.BodyFat &&
                        (value.Number > 100 || value.Measured is not { } measured || measured < range.Start || measured >= range.End) ||
                        metric == HealthMeasure.Weight &&
                        (value.Measured is not { } time || time < range.Start || time >= range.End ||
                         value.Origins.Length != 1 || string.IsNullOrWhiteSpace(value.Origins[0].Id) || value.Number <= 0))
                        throw new IOException("Invalid connected reading.");
                    return value;
                }
                catch (UnauthorizedAccessException ex) { throw new IOException("Access changed.", ex); }
            }
        }
    }
}
