using CalorieContext.Mobile;

internal static class MobileFastingAccessChecks
{
    internal static void Run()
    {
        var zone = TimeZoneInfo.Utc;
        var start = new DateTimeOffset(2026, 12, 24, 22, 0, 0, TimeSpan.Zero);
        var cutoff = start.AddHours(2);
        var end = start.AddHours(10);
        var daily = new FastingPlan(new(22, 0), new(8, 0), true, start.AddHours(-1));
        var free = new PremiumStatus(PremiumMode.Free, PremiumPlan.Monthly, TrialEnds: cutoff);
        var expired = new PremiumStatus(PremiumMode.Expired, PremiumPlan.Monthly, PaidUntil: cutoff);
        var finish = daily.ForAccess(free, zone);
        Require(daily.ForAccess(expired, zone) == finish
            && daily.ForAccess(new(PremiumMode.Canceled, PremiumPlan.Monthly, PaidUntil: end), zone) == daily
            && daily.ForAccess(new(PremiumMode.LastDay, PremiumPlan.Annual, TrialEnds: end), zone) == daily,
            "Trial and paid access last to the cutoff and use the same finish-only policy after it.");
        Require(finish.Check(cutoff, zone) == new FastingStatus(new FastingWindow(start, end), null)
            && finish.CheckAdvanceReminder(cutoff, zone, null).NextAlert == end.AddMinutes(-15)
            && finish.CheckAdvanceReminder(end.AddMinutes(-15), zone, end.AddMinutes(-15)).EndingSoon == end
            && finish.CheckCompletion(end, zone, end) == new FastingCompletion(true, null),
            "An overnight fast keeps its timer and end alerts across expiry.");
        Require(finish.CheckStartReminder(start.AddDays(1), zone, start.AddDays(1)) == default
            && finish.Check(start.AddDays(1), zone).Active is null
            && finish.CheckCompletion(end.AddDays(1), zone, end.AddDays(1)) == default
            && daily.Check(start.AddDays(1), zone).Active is not null,
            "No new automatic starts or orphan end alarms occur, and the original schedule is unchanged.");
        foreach (var boundary in new DateTimeOffset?[] { null, start.AddMinutes(-5), start })
        {
            var paused = daily.ForAccess(free with { TrialEnds = boundary }, zone);
            Require(paused.Check(cutoff, zone) == default && paused.CheckCompletion(end, zone, end) == default
                && paused.CheckAdvanceReminder(cutoff, zone, null) == default,
                "A start at or after expiry must not start a timer or deliver reminders.");
        }
        var stopped = daily.StopNow(cutoff.AddMinutes(1), zone).ForAccess(free, zone);
        Require(stopped.Check(cutoff.AddMinutes(2), zone).Active is null
            && stopped.CheckCompletion(end, zone, end) == default, "Stop cancels an in-progress automatic fast.");
        var manual = (daily with { Automatic = false }).StartNow(start, zone);
        Require(manual.ForAccess(expired, zone).Check(cutoff, zone).Active == manual.Manual
            && manual.StopNow(cutoff, zone).ForAccess(expired, zone).Check(cutoff, zone).Active is null
            && manual.ForAccess(expired with { PaidUntil = start.AddMinutes(-1) }, zone).Check(cutoff, zone).Active is null,
            "A previously started manual fast can finish or be stopped, but later starts are excluded.");
        Console.WriteLine("Android fasting access passed for overnight, manual, stopped, and recurring windows.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
