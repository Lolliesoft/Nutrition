using CalorieContext.Mobile;

internal static class MobileAccessReminderChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        var utc = TimeZoneInfo.Utc;
        var start = new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero);
        var end = start.AddDays(10);
        PremiumStatus Status(int day) => new(day <= 10 ? PremiumMode.Trial : PremiumMode.Free,
            PremiumPlan.Annual, TrialEnds: end, TrialDay: day);
        var daily = new AccessReminderSchedule(AccessReminderFrequency.Daily, 0, -1, start);
        var limited = daily with { Frequency = AccessReminderFrequency.TwoAlerts };
        var slot = start.AddHours(2);
        int[] prompts = [8, 10, 28, 30, 48, 50, 98, 100];
        int[] days = [.. Enumerable.Range(1, 10), .. Enumerable.Range(21, 10),
            .. Enumerable.Range(41, 10), .. Enumerable.Range(91, 10)];

        foreach (var (rule, expected) in new[]
        {
            (daily, days), (limited, prompts), (daily with { Frequency = AccessReminderFrequency.Off }, Array.Empty<int>())
        })
        {
            for (int day = 1; day <= 101; day++)
            {
                var morning = slot.AddDays(day - 1);
                var current = Status(day);
                var (next, due) = rule.Check(current, morning, utc);
                int following = expected.FirstOrDefault(d => d > day);
                Check(due == expected.Contains(day) && next == (following > 0 ? slot.AddDays(following - 1) : (DateTimeOffset?)null),
                    $"Wrong access reminder or subsequent alarm on day {day} for {rule.Frequency}.");
                if (!due) continue;
                Check(rule.Check(current, morning.AddMinutes(-1), utc) == (morning, false), "Alerts cannot fire early.");
                var sent = rule with { SentTrialDay = day };
                Check(sent.Check(current, morning, utc) == (next, false), "Refresh repeated an alert.");
                Check(!rule.Check(current, morning.AddHours(10), utc).Due, "Late alerts should not be replayed at night.");
            }
        }

        var selected = Status(8);
        var now = slot.AddDays(7);
        Check(!(limited with { EnabledAt = now.AddMinutes(10) }).Check(selected, now.AddHours(1), utc).Due,
            "Late opt-in must not fire a missed reminder.");
        Check(!(limited with { SentLocalDay = DateOnly.FromDateTime(now.DateTime).DayNumber }).Check(selected, now, utc).Due,
            "Another reminder was sent on the same local day.");
        Check(!limited.Check(Status(10), now, utc).Due, "A clock rollback should not send a reminder early.");
        Check(!daily.Check(Status(9), now.AddHours(1), utc).Due, "An earlier day must not send a stale alert.");
        foreach (var mode in new[] { PremiumMode.Active, PremiumMode.Canceled, PremiumMode.Unlocked })
            Check(daily.Check(selected with { Mode = mode }, now, utc) == default, "No countdown while access is granted.");
        Check(daily.Check(default, now, utc) == default, "No alarm before first launch.");
        Check(daily.Check(Status(101), slot.AddDays(100), utc) == default, "Countdown must stop after the final deadline.");

        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC-5", TimeSpan.FromHours(-5), "Test time", "Test time");
        Check(limited.Check(selected, now, zone) == (now.AddHours(5), false), "Ten o'clock means local time.");
        Check(limited.Check(selected, now.AddHours(5), zone).Due, "A shifted local alarm should fire.");
        var late = start.AddHours(11);
        var lateTrial = selected with { TrialEnds = late.AddDays(10) };
        Check(limited.Check(lateTrial, late.AddDays(7), utc) == (now.AddDays(1), false),
            "An evening installation should not move the access boundary to local midnight.");
        Console.WriteLine("Android access reminders passed for all 101 days, opt-in, frequency, duplicate suppression, local time and paid access.");
    }
}
