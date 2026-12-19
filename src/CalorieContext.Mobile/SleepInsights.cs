namespace CalorieContext.Mobile;

internal sealed record SleepSession(HealthSource Source, DateTimeOffset Start, DateTimeOffset End, TimeSpan Awake)
{
    internal TimeSpan Duration => End - Start - Awake;

    // Clip to this session and count any overlaps only once, even for out-of-order stages.
    internal static TimeSpan AwakeTime(DateTimeOffset start, DateTimeOffset end, IEnumerable<HealthDay> stages)
    {
        TimeSpan result = TimeSpan.Zero;
        var cursor = start;
        foreach (var stage in stages.OrderBy(s => s.Start))
        {
            var left = stage.Start > cursor ? stage.Start : cursor;
            var right = stage.End > end ? end : stage.End;
            if (left < right)
            {
                result += right - left;
                cursor = right;
            }
        }
        return result;
    }
}

internal sealed record SleepBatch(SleepSession[] Sessions, bool Partial);

internal sealed record SleepNight(DateOnly Day, TimeOnly Bedtime, TimeOnly Wake, SleepSession Session)
{
    internal HealthValue Reading => new(Session.Duration.TotalMilliseconds, [Session.Source], Session.End);
    internal double Hours => Session.Duration.TotalHours;
    internal int BedMinute => Bedtime.Hour * 60 + Bedtime.Minute;
    internal int WakeMinute => Wake.Hour * 60 + Wake.Minute;
    internal double ChartValue(int metric) => metric switch
    {
        1 => BedMinute < 720 ? BedMinute + 1440 : BedMinute,
        2 => WakeMinute,
        _ => Hours
    };
}

internal sealed record SleepInsights(SleepNight[] Nights)
{
    internal bool Partial { get; init; }

    // Read the preceding evening too. Derive each day from the local wake date, including on DST changes.
    internal static async Task<SleepInsights> ReadAsync(IHealthDataProvider provider, DateOnly first, DateOnly last,
        DateTimeOffset now, TimeZoneInfo zone, string? sourceId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!provider.Allowed(HealthMeasureInfo.Sleep)) throw new IOException("Sleep access is off.");
        var start = HealthDay.For(first.AddDays(-1), zone).Start;
        var earliest = HealthDay.For(first, zone).Start.AddHours(-24);
        var range = new HealthDay(start < earliest ? start : earliest, HealthDay.For(last, zone).End);
        var batch = await provider.ReadNightsAsync(range, sourceId, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!provider.Allowed(HealthMeasureInfo.Sleep)) throw new IOException("Sleep access changed.");
        return Create(batch.Sessions, first, last, now, zone, sourceId) with { Partial = batch.Partial };
    }

    // Diagnostics can request a multi-day window. Return the latest main session in that window.
    internal static async Task<HealthValue?> LatestAsync(IHealthDataProvider provider, HealthDay window,
        DateTimeOffset now, TimeZoneInfo zone, string? sourceId, CancellationToken token)
    {
        DateOnly LocalDay(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var sleep = await ReadAsync(provider, LocalDay(window.Start), LocalDay(window.End.AddTicks(-1)),
            now, zone, sourceId, token).ConfigureAwait(false);
        return sleep.Nights.LastOrDefault()?.Reading;
    }

    internal static SleepInsights Create(IEnumerable<SleepSession> sessions, DateOnly first, DateOnly end,
        DateTimeOffset now, TimeZoneInfo zone, string? sourceId)
    {
        // One main session per local wake date. Never add overlapping sources or sum naps into a night.
        var nights = sessions.Where(s => s.Start < s.End && s.End <= now && s.End - s.Start <= TimeSpan.FromDays(1)
                && s.Duration > TimeSpan.Zero && s.Awake >= TimeSpan.Zero && !string.IsNullOrWhiteSpace(s.Source.Id)
                && (sourceId == null || s.Source.Id == sourceId))
            .Select(s =>
            {
                var wake = TimeZoneInfo.ConvertTime(s.End, zone).DateTime;
                var bed = TimeZoneInfo.ConvertTime(s.Start, zone).DateTime;
                return new SleepNight(DateOnly.FromDateTime(wake), TimeOnly.FromDateTime(bed), TimeOnly.FromDateTime(wake), s);
            })
            .Where(n => n.Day >= first && n.Day <= end)
            .GroupBy(n => n.Day)
            .Select(g => g.OrderByDescending(n => n.Hours).ThenBy(n => n.Session.Source.Id, StringComparer.Ordinal)
                .ThenBy(n => n.Session.Start).First())
            .OrderBy(n => n.Day).ToArray();
        return new(nights);
    }

    internal double? AverageHours => Nights.Length == 0 ? null : Nights.Average(n => n.Hours);

    internal double? Variation(Func<SleepNight, int> minutes)
    {
        var differences = Nights.Zip(Nights.Skip(1))
            .Where(p => p.Second.Day.DayNumber - p.First.Day.DayNumber == 1)
            .Select(p => Math.Abs(minutes(p.Second) - minutes(p.First)))
            .Select(d => (double?)Math.Min(d, 1440 - d));
        return differences.Average();
    }

    internal HealthFoodComparison Compare(IEnumerable<TrendDay> diet, ComparisonFood nutrient, ActivityGoalHistory goals)
    {
        var sleep = HealthMeasureInfo.All.Single(i => i.Metric == HealthMeasure.Sleep);
        // The food day precedes the wake date, even for a bedtime just after midnight.
        var days = Nights.Select(n => new ConnectedDay(n.Day,
            new(sleep, HealthReadState.Available, new(n.Session.Duration.TotalMilliseconds, [n.Session.Source])))).ToArray();
        return HealthFoodComparison.Compare(new(HealthMeasure.Sleep, days), diet, nutrient, goals, previousFoodDay: true);
    }
}
