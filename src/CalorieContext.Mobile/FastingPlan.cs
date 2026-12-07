namespace CalorieContext.Mobile;

internal readonly record struct FastingWindow(DateTimeOffset Start, DateTimeOffset End)
{
    internal TimeSpan Duration => End - Start;
    internal bool Contains(DateTimeOffset now) => Start <= now && now < End;
    internal bool Overlaps(FastingWindow other) => Start < other.End && other.Start < End;
}

internal readonly record struct FastingStatus(FastingWindow? Active, DateTimeOffset? NextStart)
{
    internal string Describe(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (Active is { } window)
        {
            var elapsed = now - window.Start;
            return $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00} elapsed";
        }
        if (NextStart is not { } next)
            return "Ready to start";
        var local = TimeZoneInfo.ConvertTime(next, zone);
        return $"Next start {local:ddd}, {local:t}";
    }
}

internal sealed record FastingPlan(TimeOnly Start, TimeOnly End, bool Automatic, DateTimeOffset ScheduleFrom,
    FastingWindow? Manual = null, DateTimeOffset? SkippedStart = null)
{
    private TimeSpan Duration => End.ToTimeSpan() - Start.ToTimeSpan() +
        (End < Start ? TimeSpan.FromDays(1) : TimeSpan.Zero);

    internal FastingStatus Check(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!Automatic)
            return new(Manual is { } manual && manual.Contains(now) ? manual : null, null);

        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        FastingWindow? active = Manual is { } timer && timer.Contains(now) ? timer : null;
        DateTimeOffset? next = null;
        for (int offset = -1; offset <= 3; offset++)
        {
            var window = AtDay(day.AddDays(offset), zone);
            if (window.End <= window.Start || window.Start < ScheduleFrom || window.Start == SkippedStart
                || Manual is { } recorded && window.Overlaps(recorded))
                continue;
            if (window.Contains(now))
                active ??= window;
            else if (window.Start > now)
            {
                next = window.Start;
                break;
            }
        }
        return new(active, next);
    }

    internal FastingPlan StartNow(DateTimeOffset now, TimeZoneInfo zone) =>
        Check(now, zone).Active is null ? this with { Manual = new(now, now + Duration) } : this;

    internal FastingPlan StopNow(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (Check(now, zone).Active is not { } active)
            return this;
        return active == Manual ? this with { Manual = active with { End = now } }
            : this with { SkippedStart = active.Start };
    }

    private FastingWindow AtDay(DateOnly day, TimeZoneInfo zone) =>
        new(AtWallTime(day, Start, zone), AtWallTime(End < Start ? day.AddDays(1) : day, End, zone));

    private static DateTimeOffset AtWallTime(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time);
        // Advance through a clock change that removes this wall time. Ambiguous times use standard time.
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
