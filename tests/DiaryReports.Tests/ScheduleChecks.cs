using System.Globalization;
using System.Text;
using NutritionDiary.Wpf;

internal static class ScheduleChecks
{
    internal static void Run()
    {
        var eastern = HealthSchedule.Zone("America/New_York", TimeZoneInfo.Utc)
            ?? throw new InvalidOperationException("The Eastern time zone is unavailable.");
        var january = new DateTime(2026, 1, 31, 9, 0, 0);
        var monthEnd = Event(january) with { Repeat = new(HealthRepeat.Monthly, Count: 3) };
        var days = HealthSchedule.Occurrences([monthEnd], new(new(2026, 1, 1), new(2026, 7, 31)), eastern);
        Check(days.Select(row => row.FirstDate).SequenceEqual(new DateOnly[] { new(2026, 1, 31), new(2026, 3, 31), new(2026, 5, 31) }),
            "Monthly events count actual occurrences and skip months without the selected day.");
        var beforeGap = Event(new(2026, 3, 7, 2, 30, 0)) with { Repeat = new(HealthRepeat.Daily, Count: 2) };
        var aroundGap = HealthSchedule.Occurrences([beforeGap], new(new(2026, 3, 7), new(2026, 3, 10)), eastern);
        Check(aroundGap.Select(row => row.FirstDate).SequenceEqual(new DateOnly[] { new(2026, 3, 7), new(2026, 3, 9) }) &&
            aroundGap.All(row => row.LocalStart.Hour == 2), "A nonexistent local time at the DST transition does not use up an occurrence.");
        Check(HealthSchedule.Moment(new(2026, 11, 1, 1, 30, 0), eastern)?.Offset == TimeSpan.FromHours(-4),
            "An ambiguous time uses the first occurrence.");

        var now = new DateTimeOffset(2026, 12, 2, 13, 45, 0, TimeSpan.Zero);
        var relevant = Event(new(2026, 12, 2, 9, 0, 0)) with { ReminderMinutes = 30, Repeat = new(HealthRepeat.Daily) };
        var veryOld = Event(new(2026, 10, 1, 9, 0, 0)) with { Id = 2, ReminderMinutes = 0 };
        var due = HealthSchedule.Due([relevant, veryOld], [], now, eastern);
        Check(due.Length == 1 && due[0].StartAt.UtcDateTime == new DateTime(2026, 12, 2, 14, 0, 0, DateTimeKind.Utc),
            "A reminder becomes due at its lead time and old appointments stay out of the due list.");
        var snoozed = new HealthReminderState(1, due[0].Key, false, now.AddMinutes(10));
        Check(HealthSchedule.Due([relevant], [snoozed], now.AddMinutes(2), eastern).Length == 0 &&
            HealthSchedule.Due([relevant], [snoozed], now.AddMinutes(10), eastern).Length == 1, "Snoozed reminders reappear at expiry.");
        Check(HealthSchedule.Due([relevant], [snoozed with { Dismissed = true }], now, eastern).Length == 0 &&
            HealthSchedule.Due([relevant], [snoozed with { Dismissed = true }], now.AddDays(1), eastern).Length == 1,
            "Dismissing one recurring reminder leaves the next occurrence available.");

        const string input = """
            BEGIN:VCALENDAR
            VERSION:2.0
            BEGIN:VEVENT
            UID:sample-weekly
            DTSTART;TZID="America/New_York":20261202T090000
            DTEND;TZID="America/New_York":20261202T093000
            RRULE:FREQ=WEEKLY;BYDAY=WE;COUNT=2
            SUMMARY:Lab\, follow-up\; check
            DESCRIPTION:Private first line\nPrivate second line
            LOCATION:Clinic\\West
            CATEGORIES:Lab test
            BEGIN:VALARM
            ACTION:DISPLAY
            TRIGGER:-PT30M
            END:VALARM
            END:VEVENT
            BEGIN:VEVENT
            UID:sample-allday
            DTSTART;VALUE=DATE:20261208
            SUMMARY:Two-day event
            DURATION:P2D
            END:VEVENT
            BEGIN:VEVENT
            UID:sample-complex
            DTSTART;TZID=America/New_York:20261202T090000
            RRULE:FREQ=WEEKLY;BYDAY=WE,FR
            END:VEVENT
            BEGIN:VEVENT
            UID:sample-overridden
            DTSTART:20261202T120000Z
            RRULE:FREQ=DAILY
            END:VEVENT
            BEGIN:VEVENT
            UID:sample-overridden
            RECURRENCE-ID:20261203T120000Z
            DTSTART:20261203T130000Z
            END:VEVENT
            END:VCALENDAR
            """;
        var imported = HealthCalendarFile.Read(new StringReader(input), eastern);
        Check(imported.Events.Count == 2 && imported.Skipped == 3, "Unsupported or modified series are skipped as a whole.");
        var weekly = imported.Events[0].Event;
        Check(weekly.Kind == HealthEventKind.LabTest && weekly.ReminderMinutes == 30 &&
            weekly.Title == "Lab, follow-up; check" && weekly.Location == @"Clinic\West" && weekly.Notes.Contains('\n'),
            "The importer preserves event text, a recognized zone, and a relative display alarm.");
        weekly = weekly with { Title = weekly.Title + " " + string.Concat(Enumerable.Repeat("é📅", 40)) };
        var view = HealthSchedule.Occurrences([weekly, imported.Events[1].Event], new(new(2026, 12, 2), new(2026, 12, 10)), eastern);
        Check(view.Length == 3 && view.Single(row => row.Event.AllDay).LastDate == new DateOnly(2026, 12, 9),
            "An all-day event's exclusive end preserves both visible days.");
        StringWriter output = new(CultureInfo.InvariantCulture);
        HealthCalendarFile.Write(output, view, now);
        string file = output.ToString();
        Check(!file.Contains("Private first line") && file.Split("\r\n").All(line => Encoding.UTF8.GetByteCount(line) <= 75) &&
            file.Contains("\r\n ") && file.Contains("DTSTART:20261202T140000Z"), "Calendar exports fold UTF-8 safely and preserve the instant.");
        var reopened = HealthCalendarFile.Read(new StringReader(file), eastern);
        Check(reopened.Events.Count == 3 && reopened.Skipped == 0 && reopened.Events.Select(item => item.Event.Uid).Distinct().Count() == 3 &&
            reopened.Events.Count(item => item.SeriesUid == weekly.Uid && item.Event.Title == weekly.Title) == 2,
            "Exported occurrences have separate stable IDs and round-trip through import.");
        Check(HealthSchedule.MoveMonth(new(2026, 1, 31), 1) == new DateOnly(2026, 2, 28) &&
            HealthSchedule.Range(HealthScheduleView.Week, new(2026, 12, 2), default, DayOfWeek.Monday).Start == new DateOnly(2026, 11, 30),
            "Date navigation and the configured first day of the week are respected.");
        Console.WriteLine("Health schedule recurrence, reminder timing, time zones, and iCalendar checks passed.");
    }

    private static HealthEvent Event(DateTime start) => new(1, 1, "fixture@caloriesoft.local", "Fixture", HealthEventKind.Appointment,
        start, start.AddMinutes(30), false, "", "", "", HealthRepeatRule.Once, null, null);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
