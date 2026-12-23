using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileProtectedBackupChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-protected-");
        try
        {
            CheckSchedule();
            char[] password = "A test password ² 🍲".ToCharArray();
            CheckBlocks(password);
            string cache = Directory.CreateDirectory(Path.Combine(folder.FullName, "cache")).FullName;
            Restore(folder.FullName, cache, password);
            Require(!Directory.EnumerateFileSystemEntries(cache).Any(), "Preview and scratch files must be released.");
            Console.WriteLine("Android password backup passed for streaming, retries, corruption, recovery rollback, recovery unlock and legacy ZIPs.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckSchedule()
    {
        var today = new DateTime(2026, 12, 28, 10, 0, 0);
        int start = DateOnly.FromDateTime(today).DayNumber;
        var weekly = new BackupSchedule(7, start, -1);
        Require(default(BackupSchedule).DueAt(today) == null && new BackupSchedule(8, start, -1).DueAt(today) == null,
            "No reminder without a valid opt-in.");
        Require(weekly.DueAt(today) == today.Date.AddDays(7).AddHours(9) &&
            new BackupSchedule(30, start, -1).DueAt(today) == today.Date.AddDays(30).AddHours(9),
            "Calendar intervals cross year boundaries.");
        var late = today.AddDays(26);
        Require(weekly.DueAt(late) < late && (weekly with { LastNotice = start + 26 }).DueAt(late) == late.Date.AddDays(7).AddHours(9),
            "Only one notification after missed intervals.");
        Require((weekly with { AnchorDay = start + 3 }).DueAt(today.AddDays(4)) == today.Date.AddDays(10).AddHours(9),
            "An export restarts the interval.");
        Console.WriteLine("Android backup schedule passed for disabled, weekly, 30-day, delayed and reset reminders.");
    }

    private static void CheckBlocks(char[] password)
    {
        byte[] data = new byte[AndroidBackupFile.BlockBytes * 2 + 9];
        new Random(354).NextBytes(data);
        using var plain = new MemoryStream(data);
        using var output = new MemoryStream();
        Reject(() => AndroidBackupFile.Protect(plain, output, "short"));
        Reject(() => AndroidBackupFile.Protect(plain, output, "             "));
        AndroidBackupFile.Protect(plain, output, password);
        using var copy = new MemoryStream();
        AndroidBackupFile.Protect(plain, copy, password);
        Require(!copy.ToArray().SequenceEqual(output.ToArray()), "Independent exports must differ.");
        using var result = new MemoryStream();
        AndroidBackupFile.Decrypt(output, result, password);
        Require(result.ToArray().SequenceEqual(data), "Multiple complete blocks and a short final block round-trip.");
        var bytes = output.ToArray();
        Reject(() => AndroidBackupFile.Decrypt(new MemoryStream(bytes[..^1]), Stream.Null, password));
        Reject(() => AndroidBackupFile.Decrypt(new MemoryStream([..bytes, 0]), Stream.Null, password));
        foreach (int index in new[] { 8, 16, 19, AndroidBackupFile.BlockBytes + 50, bytes.Length - 1 })
        {
            bytes[index] ^= 1;
            Reject(() => AndroidBackupFile.Decrypt(new MemoryStream(bytes), Stream.Null, password));
            bytes[index] ^= 1;
        }
    }

    private static void Restore(string folder, string cache, char[] password)
    {
        var original = new DiaryStore(Path.Combine(folder, "original.sqlite"));
        var current = new DiaryStore(Path.Combine(folder, "current.sqlite"));
        var today = new DateOnly(2026, 12, 22);
        var savedAt = DateTimeOffset.UtcNow;
        original.Save(new(0, today, "Lunch", "Lunch", 140, null, new Nutrition(203, 11, 24, 7)));
        current.SaveDiaryNote(today, "Only in recovery");
        using var legacy = new MemoryStream();
        original.StageVerifiedBackup(legacy, cache, savedAt);
        using (var preview = AndroidBackupFile.Open(new Pipe(legacy.ToArray()), cache).Preview)
            Require(preview?.Summary.Entries == 1, "Unencrypted provider stream opens directly.");
        using var file = new MemoryStream();
        var expected = original.StageVerifiedBackup(file, cache, savedAt, password);
        using var locked = AndroidBackupFile.Open(new Pipe(file.ToArray()), cache).Locked
            ?? throw new Exception("The protected backup must require a password.");
        Reject(() => AndroidBackupFile.Unlock(locked, cache, "Wrong password!"));
        using var selected = AndroidBackupFile.Unlock(locked, cache, password);
        Require(expected.Entries == 1 && selected.Summary.Entries == 1 && current.ReadStorage().FoodEntries == 0,
            "Retrying and previewing must leave the current diary intact.");
        bool failed = false;
        try { current.RestoreAndroidBackup(selected, cache, _ => throw new IOException("Interrupted save"), password); }
        catch (IOException) { failed = true; }
        Require(failed && current.ReadStorage().FoodEntries == 0, "A recovery write failure must cancel replacement.");
        using var recovery = new MemoryStream();
        current.RestoreAndroidBackup(selected, cache, stream => stream.CopyTo(recovery), password);
        Require(current.ReadStorage().FoodEntries == 1, "Restored the original diary.");
        recovery.Position = 0;
        using var previousFile = AndroidBackupFile.Open(recovery, cache).Locked
            ?? throw new Exception("The recovery copy must also be protected.");
        using var previous = AndroidBackupFile.Unlock(previousFile, cache, password);
        Require(previous.Summary.DiaryNotes == 1 && previous.Summary.Entries == 0, "Recovery contains the pre-restore diary.");
    }

    private sealed class Pipe(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override bool CanSeek => false;
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(3, buffer.Length)]);
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(373, count));
    }

    private static void Reject(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Expected backup rejection.");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }
}
