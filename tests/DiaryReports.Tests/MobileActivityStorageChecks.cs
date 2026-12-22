using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileActivityStorageChecks
{
    private static readonly DateOnly Day = new(2026, 12, 22);
    private static readonly DateTimeOffset SavedAt = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Activity picker storage · " + reason);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-activity-picker-");
        try
        {
            var path = Path.Combine(folder.FullName, "activities.db");
            var store = new DiaryStore(path);
            Check(store.ReadActivityFavorites().Length == 0 && store.ReadRecentActivities(Day).Length == 0,
                "Existing diaries without favorites and empty check-in histories start empty.");
            CheckHistory(store);
            CheckLimit(new DiaryStore(Path.Combine(folder.FullName, "limit.db")));
            CheckFavorites(store);
            CheckRestore(folder.FullName, new DiaryStore(path));
            CheckInvalidBackup(folder.FullName, path);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
        Console.WriteLine("Android activity recents, favorites and backup validation passed.");
    }

    private static void CheckHistory(DiaryStore store)
    {
        var prior = Day.AddDays(-1);
        var estimate = new DiaryActivityEnergy(117.6, "met", Weight: 80, Met: 3.8);
        store.SaveActivity(new(0, Day, "Walking", 30) { Energy = estimate });
        store.SaveActivity(new(0, Day, "Élan", 19) { Energy = new(0, "manual-active") });
        var start = HealthDay.For(Day, TimeZoneInfo.Utc).Start.AddHours(8);
        var watch = new ConnectedWorkout("session", new HealthSource("watch.example", "Watch"),
            "Swimming", start, start.AddMinutes(40));
        Check(store.TryImportWorkout(Day, watch, null, TimeZoneInfo.Utc, start.AddHours(1),
            new WorkoutDetails("Watch", "Swimming", 1000, 325, 120)), "Import the watch reading.");
        // The newest IDs are intentionally on earlier and later diary dates.
        store.SaveActivity(new(0, prior, "swimming", 15) { Energy = new(94, "manual-active") });
        store.SaveActivity(new(0, prior, "Skating", 12));
        store.SaveActivity(new(0, prior, "ÉLAN", 8));
        store.SaveActivity(new(0, Day.AddDays(1), "Walking", 99));
        var recent = store.ReadRecentActivities(Day);
        Check(recent.Select(a => a.Name).SequenceEqual(["Swimming", "Élan", "Walking", "Skating"]),
            "Use descending day then ID. Deduplicate across devices and accented case variants.");
        Check(recent[0].Energy == null && recent[0].Minutes == 40 && recent[1].Energy?.Calories == 0 &&
            recent[2].Energy == estimate && recent[2].Minutes == 30 && recent[3].Day == prior,
            "Preserve the latest saved duration and energy. Never fill an unknown value from a watch or older check-in.");
        Check(store.ReadRecentActivities(prior.AddDays(-1)).Length == 0 &&
            store.ReadRecentActivities(prior).Select(a => a.Name).SequenceEqual(["ÉLAN", "Skating", "swimming"]) &&
            store.ReadRecentActivities(Day.AddDays(1))[0] is { Name: "Walking", Minutes: 99, Energy: null },
            "Apply the inclusive date cutoff before choosing the latest entry per name.");
    }

    private static void CheckLimit(DiaryStore store)
    {
        for (int i = 1; i <= 32; i++) store.SaveActivity(new(0, Day, $"Sport {i}", i));
        store.SaveActivity(new(0, Day, "SPORT 32", 40));
        var latest = store.ReadRecentActivities(Day);
        Check(latest.Length == 30 && latest[0] is { Name: "SPORT 32", Minutes: 40 } &&
            latest.Skip(1).Select(a => a.Name).SequenceEqual(Enumerable.Range(3, 29).Reverse().Select(i => $"Sport {i}")),
            "Apply the 30-item cap after removing duplicates.");
        store.DeleteActivity(latest[0]);
        Check(store.ReadRecentActivities(Day)[0] is { Name: "Sport 32", Minutes: 32 },
            "Deleting the newest check-in reveals the previous one.");
    }

    private static void CheckFavorites(DiaryStore store)
    {
        store.SetActivityFavorite("  Swimming  ", true);
        store.SetActivityFavorite("Swimming", true, manual: true);
        store.SetActivityFavorite("SWIMMING", true);
        store.SetActivityFavorite("Élan", true);
        store.SetActivityFavorite("élan", true);
        store.SetActivityFavorite("ÉLAN", false);
        store.SetActivityFavorite("Élan", false);
        store.SetActivityFavorite("Coach's set [A]*?", true);
        var longest = new string('x', ActivityCheckIn.MaxNameLength);
        store.SetActivityFavorite(longest, true);
        Check(store.ReadActivityFavorites().SequenceEqual(["Coach's set [A]*?", "Swimming", longest]),
            "Trim, preserve the original spelling, and accept literal punctuation and unlogged names.");
        store.SetActivityFavorite(longest, false);
        foreach (string invalid in new[] { "", "  ", "Bad\nname", "Bad\0name", longest + "x" })
        {
            bool rejected = false;
            try { store.SetActivityFavorite(invalid, true); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "Reject blank, control-character and oversized favorites.");
        }
        Check(store.ReadActivityFavorites().SequenceEqual(["Coach's set [A]*?", "Swimming"]) &&
            store.ReadRecentActivities(Day).Length == 4, "Favorite changes must never create diary entries.");
    }

    private static void CheckRestore(string folder, DiaryStore reopened)
    {
        string[] expected = ["Coach's set [A]*?", "Swimming"];
        Check(reopened.ReadActivityFavorites().SequenceEqual(expected), "Favorites survive reopening the database.");
        using var archive = new MemoryStream();
        reopened.StageVerifiedBackup(archive, folder, SavedAt);
        using var preview = DiaryStore.PrepareAndroidBackup(archive, folder);
        var target = new DiaryStore(Path.Combine(folder, "restored.db"));
        target.SetActivityFavorite("Previously starred", true);
        Check(target.HasBackupData(), "A favorite alone requires a recovery copy.");
        using var recovery = new MemoryStream();
        target.RestoreAndroidBackup(preview, folder, stream => stream.CopyTo(recovery));
        Check(target.ReadActivityFavorites().SequenceEqual(expected) &&
            target.ReadActivityFavorites(manual: true).SequenceEqual(["Swimming"]) &&
            target.ReadRecentActivities(Day).SequenceEqual(reopened.ReadRecentActivities(Day)),
            "Restoring replaces prior favorites and preserves activity IDs, dates, recency and energy.");
        target.SetActivityFavorite(" swimming ", false);
        Check(target.ReadActivityFavorites().SequenceEqual(["Coach's set [A]*?"]) &&
            target.ReadActivityFavorites(manual: true).SequenceEqual(["Swimming"]),
            "Removing a catalog favorite leaves a same-named manual activity starred.");
        recovery.Position = 0;
        using var original = DiaryStore.PrepareAndroidBackup(recovery, folder);
        var recovered = new DiaryStore(Path.Combine(folder, "recovered.db"));
        recovered.RestoreAndroidBackup(original, folder, null);
        Check(recovered.ReadActivityFavorites().SequenceEqual(["Previously starred"]) &&
            recovered.ReadRecentActivities(Day).Length == 0, "Recovery restores a favorites-only diary.");
    }

    private static void CheckInvalidBackup(string folder, string path)
    {
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO settings (key, value) VALUES ('activity_favorite:SWIMMING', 1);";
            command.ExecuteNonQuery();
        }
        using var archive = new MemoryStream();
        new DiaryStore(path).ExportBackup(archive, folder, SavedAt);
        archive.Position = 0;
        try { using var preview = DiaryStore.PrepareAndroidBackup(archive, folder); }
        catch (InvalidDataException error) when (error.Message.Contains("activity favorite", StringComparison.OrdinalIgnoreCase)) { return; }
        throw new InvalidOperationException("A duplicate favorite should fail backup preview before any restore.");
    }
}
