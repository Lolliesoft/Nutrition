namespace CalorieContext.Mobile;

// Local calendar days. A verified export and an actual reminder both start a
// fresh interval. Reopening the app or missing a week cannot queue a burst.
internal readonly record struct BackupSchedule(int Days, int AnchorDay, int LastNotice)
{
    internal DateTime? DueAt(DateTime now)
    {
        if (Days is not (7 or 30)) return null;
        int today = DateOnly.FromDateTime(now).DayNumber;
        int start = AnchorDay >= 0 && AnchorDay <= today ? AnchorDay : today;
        if (LastNotice > start && LastNotice <= today) start = LastNotice;
        return DateOnly.FromDayNumber(start + Days).ToDateTime(new TimeOnly(9, 0));
    }
}
