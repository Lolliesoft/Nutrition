using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

internal static class MobileHealthScheduleChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-health-schedule-");
        try
        {
            string path = Path.Combine(folder.FullName, "diary.sqlite");
            var diary = new DiaryStore(path);
            var day = new DateOnly(2027, 1, 31);
            diary.SaveDiaryNote(day, "Existing diary note");
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = MobileHealthRecordChecks.RemoveHealthRecordTables +
                    "DROP TABLE health_events; PRAGMA user_version = 11;";
                command.ExecuteNonQuery();
            }
            using var oldArchive = new MemoryStream();
            using (var snapshot = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                DiaryBackupArchive.WriteAndroid(snapshot, oldArchive, DateTimeOffset.UnixEpoch);
            oldArchive.Position = 0;
            using var oldBackup = DiaryStore.PrepareAndroidBackup(oldArchive, folder.FullName);
            Require(oldBackup.SchemaVersion == 11 && oldBackup.Summary.HealthEvents == 0 &&
                diary.ReadHealthEvents().Count == 0 && diary.ReadDailyOverview(day, day).Note == "Existing diary note",
                "A version 11 diary upgrades with its note and an empty health schedule.");

            var start = day.ToDateTime(new TimeOnly(9, 0));
            diary.SaveHealthEvent(new(0, 0, Guid.NewGuid().ToString("N"), "  QA lab appointment ",
                HealthEventKind.LabTest, start, start.AddHours(1), false, TimeZoneInfo.Utc.Id, "Clinic",
                "Bring forms", new(HealthRepeat.Monthly), 60, null));
            var saved = diary.ReadHealthEvents().Single();
            var afterFirst = new DateTimeOffset(start.AddHours(2), TimeSpan.Zero);
            var next = HealthScheduleAgenda.OccurrencesAhead(saved, afterFirst, TimeZoneInfo.Utc).First();
            Require(saved is { Revision: 1, Title: "QA lab appointment", ReminderMinutes: 60 } &&
                next.SourceStart == new DateTime(2027, 3, 31, 9, 0, 0),
                "The uploaded-free schedule stores its reminder and follows the desktop monthly rule for short months.");

            diary.SaveHealthEvent(saved with { Title = "Edited lab appointment", Repeat = new(HealthRepeat.Weekly) });
            var edited = diary.ReadHealthEvents().Single();
            Require(edited.Revision == 2 && HealthScheduleAgenda.OccurrencesAhead(edited, afterFirst, TimeZoneInfo.Utc)
                .First().SourceStart == start.AddDays(7), "Editing updates the series and its next occurrence.");
            try
            {
                diary.SaveHealthEvent(saved with { Title = "Stale edit" });
                throw new InvalidOperationException("A stale edit overwrote the schedule.");
            }
            catch (InvalidDataException) { }

            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder.FullName, DateTimeOffset.UnixEpoch);
            archive.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(backup, folder.FullName, saveRecovery: null);
            Require(backup.Summary.HealthEvents == 1 && restored.ReadHealthEvents().Single() == edited,
                "Android backup and restore preserve the series and reminder settings.");
            restored.DeleteHealthEvent(edited);
            Require(restored.ReadHealthEvents().Count == 0, "Deleting the series removes its schedule.");
            restored.SaveHealthEvent(edited with { Id = 0, Revision = 0 });
            restored.RestoreAndroidBackup(oldBackup, folder.FullName, saveRecovery: recovery => recovery.CopyTo(Stream.Null));
            Require(restored.ReadHealthEvents().Count == 0 && restored.ReadDailyOverview(day, day).Note == "Existing diary note",
                "Restoring a version 11 backup clears the schedule and restores the diary.");
            CheckCalendarTransfer(folder.FullName);
            Console.WriteLine("Android Health Schedule passed for migration, desktop recurrence, updates, deletion, and backup restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckCalendarTransfer(string folder)
    {
        var utc = TimeZoneInfo.Utc;
        var eastern = HealthSchedule.Zone("America/New_York", utc)!;
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var start = new DateTime(2027, 1, 5, 9, 0, 0);
        var weekly = new HealthEvent(0, 0, "desktop-weekly@example.invalid", "Weekly lab", HealthEventKind.LabTest,
            start, start.AddMinutes(35), false, eastern.Id, "Clinic, first floor", "Private note",
            new(HealthRepeat.Weekly, 2, Count: 8), 35, null);
        var allDay = weekly with
        {
            Uid = "desktop-all-day@example.invalid", Title = "All-day follow-up", Kind = HealthEventKind.FollowUp,
            Start = new DateTime(2027, 1, 6), End = new DateTime(2027, 1, 8), AllDay = true, ZoneId = "",
            Repeat = new(HealthRepeat.Daily, Count: 2), ReminderMinutes = 60
        };
        var instant = weekly with
        {
            Uid = "desktop-monthly@example.invalid", Title = "Refill", Kind = HealthEventKind.Refill,
            Start = new DateTime(2027, 1, 31, 17, 0, 0), End = new DateTime(2027, 1, 31, 17, 0, 0), ZoneId = "UTC",
            Repeat = new(HealthRepeat.Monthly, Until: new DateTime(2027, 4, 30, 18, 0, 0)), ReminderMinutes = 0
        };
        using var windowsFile = new StringWriter();
        HealthCalendarFile.WriteSchedule(windowsFile, [weekly, allDay, instant], eastern, now);
        string file = windowsFile.ToString();
        Require(file.Contains("BEGIN:VTIMEZONE", StringComparison.Ordinal) &&
            file.Contains("RRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=8", StringComparison.Ordinal) &&
            file.Contains("RRULE:FREQ=MONTHLY;UNTIL=20270430T180000Z", StringComparison.Ordinal) &&
            !file.Contains("Private note", StringComparison.Ordinal),
            "Windows exports each series and its time zone, excludes private notes, and stores inclusive repeat limits.");

        var diary = new DiaryStore(Path.Combine(folder, "calendar-transfer.sqlite"));
        var parsed = HealthCalendarFile.Read(new StringReader(file), utc);
        var preview = diary.ReviewHealthCalendar(parsed with
        {
            Events = [.. parsed.Events, parsed.Events[0], new CalendarImportEvent(instant with
                { Uid = "unsupported-interval@example.invalid", Repeat = new(HealthRepeat.Monthly, 13) }, null)]
        });
        Require(preview is { Events.Count: 3, Duplicates: 1, Skipped: 1 } && diary.ReadHealthEvents().Count == 0,
            "Preview counts ready, duplicate, and unsupported events before a write.");
        var added = diary.ImportHealthCalendar(preview);
        Require(added == new CalendarTransferResult(3, 1, 1, RemindersAdded: true) &&
            diary.ImportHealthCalendar(preview) == new CalendarTransferResult(0, 4, 1, RemindersAdded: false) &&
            diary.ReviewHealthCalendar(parsed) is { Events.Count: 0, Duplicates: 3, Skipped: 0 },
            "Repeat import and confirmation of an old preview preserve the events already present.");

        var saved = diary.ReadHealthEvents();
        var savedInstant = saved.Single(item => item.Uid == instant.Uid);
        var nextReminder = HealthScheduleAgenda.OccurrencesAhead(savedInstant,
            new DateTimeOffset(instant.Start, TimeSpan.Zero), utc, includeEndingAtStart: true).First();
        Require(savedInstant.Start == savedInstant.End && nextReminder.SourceStart == instant.Start,
            "A queued reminder can still find the occurrence of a timed event with no duration.");
        using var androidFile = new StringWriter();
        HealthCalendarFile.WriteSchedule(androidFile, saved, utc, now);
        var returned = HealthCalendarFile.Read(new StringReader(androidFile.ToString()), eastern);
        foreach (var original in new[] { weekly, allDay, instant })
        {
            var item = returned.Events.Single(row => row.Event.Uid == original.Uid).Event;
            var transferredZone = HealthSchedule.Zone(item.ZoneId, eastern)!;
            var originalZone = HealthSchedule.Zone(original.ZoneId, eastern)!;
            Require(item.Start == original.Start && item.End == original.End && item.AllDay == original.AllDay &&
                item.Title == original.Title && item.Kind == original.Kind && item.Location == original.Location &&
                item.Repeat == original.Repeat && item.ReminderMinutes == original.ReminderMinutes &&
                transferredZone.HasSameRules(originalZone), "The returned calendar preserves the event fields.");
        }
        var returnedWeekly = returned.Events.Single(row => row.Event.Uid == weekly.Uid).Event;
        var occurrences = HealthSchedule.Occurrences([returnedWeekly], new(new(2027, 1, 1), new(2027, 4, 30)), eastern);
        Require(occurrences.Length == 8 && occurrences.All(row => row.LocalStart.Hour == 9) &&
            occurrences[0].StartAt.Offset != occurrences[^1].StartAt.Offset,
            "The repeating event stays at its local time across a daylight-saving change.");
        Console.WriteLine("Health calendar transfer passed for Windows-to-Android round trip, preview, duplicate protection, repeats and reminders.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
