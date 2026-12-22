namespace CalorieContext.Mobile;

internal readonly record struct FastingWindow(DateTimeOffset Start, DateTimeOffset End)
{
    internal TimeSpan Duration => End - Start;
    internal bool Contains(DateTimeOffset now) => Start <= now && now < End;
    internal bool Overlaps(FastingWindow other) => Start < other.End && other.Start < End;
}

internal readonly record struct FastingStatus(FastingWindow? Active, DateTimeOffset? NextStart, bool Finished = false)
{
    internal string Describe(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (Active is { } window)
        {
            var remaining = TimeSpan.FromSeconds(Math.Ceiling((window.End - now).TotalSeconds));
            return $"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00} remaining";
        }
        if (NextStart is not { } next)
            return Finished ? "Scheduled fast ended" : "Ready to start";
        var local = TimeZoneInfo.ConvertTime(next, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        return local.Date == today
            ? $"Starts today · {local:ddd, MMM d} · {local:t}"
            : $"Starts {local:ddd, MMM d, yyyy} · {local:t}";
    }
}

internal readonly record struct FastingCompletion(bool Due, DateTimeOffset? NextEnd);
internal readonly record struct FastingStartReminder(bool Due, DateTimeOffset? NextStart);
internal readonly record struct FastingAdvanceReminder(DateTimeOffset? EndingSoon, DateTimeOffset? NextAlert);

internal sealed record FastingPlan(TimeOnly Start, TimeOnly End, bool Automatic, DateTimeOffset ScheduleFrom,
    FastingWindow? Manual = null, DateTimeOffset? SkippedStart = null, DateOnly? StartDay = null, bool RepeatDaily = true)
{
    private TimeSpan Duration => End.ToTimeSpan() - Start.ToTimeSpan() +
        (End < Start ? TimeSpan.FromDays(1) : TimeSpan.Zero);

    internal FastingStatus Check(DateTimeOffset now, TimeZoneInfo zone)
    {
        FastingWindow? active = Manual is { } timer && timer.Contains(now) ? timer : null;
        if (!Automatic)
            return new(active, null);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var first = today == DateOnly.MinValue ? today : today.AddDays(-1);
        if (!RepeatDaily || StartDay > first)
            first = StartDay ?? first;
        // One manual session can cover two daily windows, including an overnight window.
        int attempts = RepeatDaily ? 5 : 1;
        for (int offset = 0; offset < attempts && offset < DateOnly.MaxValue.DayNumber - first.DayNumber; offset++)
        {
            var window = AtDay(first.AddDays(offset), zone);
            if (window.End <= window.Start || (StartDay is null && window.Start < ScheduleFrom) || window.Start == SkippedStart
                || Manual is { } recorded && window.Overlaps(recorded))
                continue;
            if (window.Contains(now))
                active ??= window;
            else if (window.Start > now)
                return new(active, window.Start);
        }
        return new(active, null, Finished: !RepeatDaily && active is null);
    }

    internal FastingCompletion CheckCompletion(DateTimeOffset now, TimeZoneInfo zone, DateTimeOffset? armedEnd)
    {
        var status = Check(now, zone);
        var nextEnd = status.Active?.End
            ?? (status.NextStart is { } start ? Check(start, zone).Active?.End : null);
        // Confirm the armed window still exists in the latest plan, including any manual stop or edit.
        bool due = armedEnd is { } end && end <= now && now - end <= TimeSpan.FromHours(1)
            && Check(end.AddTicks(-1), zone).Active?.End == end;
        return new(due, nextEnd);
    }

    internal FastingStartReminder CheckStartReminder(DateTimeOffset now, TimeZoneInfo zone, DateTimeOffset? armedStart)
    {
        if (!Automatic)
            return default;
        var status = Check(now, zone);
        // A delayed alert is useful only while this scheduled fast is still running.
        bool due = armedStart is { } start && status.Active is { } active && active.Start == start
            && active != Manual && now - start <= TimeSpan.FromHours(1);
        return new(due, status.NextStart);
    }

    internal FastingAdvanceReminder CheckAdvanceReminder(DateTimeOffset now, TimeZoneInfo zone, DateTimeOffset? armed)
    {
        var lead = TimeSpan.FromMinutes(15);
        var status = Check(now, zone);
        DateTimeOffset? endingSoon = null;
        if (status.Active is { } active && active.Duration > lead)
        {
            var when = active.End - lead;
            if (when > now) return new(null, when);
            // A delayed alarm is relevant only to the same, still-running fast.
            if (armed == when) endingSoon = active.End;
        }
        // Re-arm even if start and completion notifications are both disabled.
        // Look past a short window at a daylight-saving transition.
        for (int i = 0; i < 3 && status.NextStart is { } start; i++)
        {
            status = Check(start, zone);
            if (status.Active is { } next && next.Duration > lead)
                return new(endingSoon, next.End - lead);
        }
        return new(endingSoon, null);
    }

    internal FastingPlan StartNow(DateTimeOffset now, TimeZoneInfo zone) =>
        Check(now, zone).Active is null ? this with { Manual = new(now, now + Duration) } : this;

    // A schedule is calculated from the clock, not a series of stored start events.
    // Project just the window spanning the last instant of access as a one-off timer.
    // Never save this view over the user's schedule. The original is needed for Stop.
    internal FastingPlan ForAccess(PremiumStatus access, TimeZoneInfo zone)
    {
        if (access.Allows(PremiumFeature.Fasting)) return this;
        var until = access.PaidUntil ?? access.TrialEnds;
        var window = until is { } end && end > ScheduleFrom
            ? Check(end.AddTicks(-1), zone).Active : null;
        return this with { Automatic = false, Manual = window };
    }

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
