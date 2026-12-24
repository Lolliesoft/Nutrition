namespace CalorieContext.Mobile;

internal enum AccessReminderFrequency { Off, TwoAlerts, Daily }

// Eligibility uses the install's elapsed 24-hour days. Delivery uses local
// mornings, independently of the selected diary date and the health schedule.
internal readonly record struct AccessReminderSchedule(AccessReminderFrequency Frequency,
    int SentTrialDay, int SentLocalDay, DateTimeOffset EnabledAt)
{
    internal (DateTimeOffset? Next, bool Due) Check(PremiumStatus status, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (Frequency is not (AccessReminderFrequency.TwoAlerts or AccessReminderFrequency.Daily) ||
            status.NextChange is null || status.TrialEnds is not { } trialEnd) return default;

        var start = trialEnd.ToUniversalTime().AddDays(-LocalTrial.Days);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        bool due = false;
        int last = SentTrialDay;
        // A single alarm handles the next eligible slot, including gaps between milestones.
        for (int offset = 0; offset <= LocalTrial.ReadOnlyDay; offset++)
        {
            var date = today.AddDays(offset);
            if (date.DayNumber <= SentLocalDay) continue;
            var local = date.ToDateTime(new TimeOnly(10, 0));
            if (zone.IsInvalidTime(local)) continue;
            DateTimeOffset slot = TimeZoneInfo.ConvertTimeToUtc(local, zone);
            if (slot < start || slot < EnabledAt) continue;
            int day = (slot - start).Days + 1;
            if (day <= last || day < status.TrialDay) continue;
            var milestone = AccessChange.All.FirstOrDefault(change => change.LockDay > day);
            if (milestone == null) break;
            int remaining = milestone.LockDay - day;
            if (remaining > 10 || Frequency == AccessReminderFrequency.TwoAlerts && remaining is not (3 or 1))
                continue;
            if (slot > now) return (slot, due);
            // Never replay missed days or wake a user late in the evening.
            if (day == status.TrialDay && now - slot < TimeSpan.FromHours(8))
            {
                due = true;
                last = day;
            }
        }
        return (null, due);
    }
}
