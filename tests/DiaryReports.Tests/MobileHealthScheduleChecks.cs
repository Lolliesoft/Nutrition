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
                command.CommandText = "DROP TABLE health_events; PRAGMA user_version = 11;";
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
            Console.WriteLine("Android Health Schedule passed for migration, desktop recurrence, updates, deletion, and backup restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
