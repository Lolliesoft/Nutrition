using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record StreakBadge(int Days, string Title, string Message)
{
    internal static readonly StreakBadge[] All =
    [
        new(3, "Three days in a row!", "You made time for your diary three days running. That’s a good start."),
        new(7, "A whole week!", "You logged food for seven days in a row. That’s seven times you made time for yourself."),
        new(14, "Two weeks of logging!", "You kept your diary going for 14 days. Take a moment to see what you’ve learned."),
        new(30, "Thirty days together!", "You’ve built a month of entries, one day at a time. That takes persistence."),
        new(100, "A hundred days!", "One hundred days of showing up for yourself. That’s worth celebrating.")
    ];

    internal static StreakBadge? For(int days) => Array.Find(All, badge => badge.Days == days);
    internal string Key => $"diary_badge_{Days}";
}

internal sealed record StreakOptions(bool Visible, bool Celebrate, bool Confetti);
internal sealed record StreakHistory(DiaryStreak Streak, StreakOptions Options, Dictionary<int, DateOnly> Earned);
internal sealed record StreakCelebration(StreakBadge Badge, DateOnly Day, bool Confetti, int Generation);

internal sealed partial class DiaryStore
{
    private const string CelebrateKey = "diary_streak_celebrate";
    private const string ConfettiKey = "diary_streak_confetti";
    private StreakCelebration? pendingCelebration;

    private static StreakOptions ReadStreakOptions(SqliteConnection db, SqliteTransaction tx) => new(
        ReadStreakVisibility(db, tx), (ReadNumberSetting(db, tx, CelebrateKey) ?? 1) == 1,
        (ReadNumberSetting(db, tx, ConfettiKey) ?? 1) == 1);

    internal void SaveStreakOptions(StreakOptions options)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        WriteNumberSetting(db, tx, StreakKey, options.Visible ? 1 : 0);
        WriteNumberSetting(db, tx, CelebrateKey, options.Celebrate ? 1 : 0);
        WriteNumberSetting(db, tx, ConfettiKey, options.Confetti ? 1 : 0);
        tx.Commit();
        Interlocked.Exchange(ref pendingCelebration, null);
    }

    internal StreakHistory ReadStreakHistory()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var today = PlanDay();
        // Existing and imported diary days unlock badges quietly. Never queue an
        // animation while reading history, rendering a dashboard or restoring data.
        var earned = new Dictionary<int, DateOnly>();
        var streak = ReadStreak(db, tx, today, earned);
        foreach (var badge in StreakBadge.All)
            if (ReadNumberSetting(db, tx, badge.Key) is double stamp && stamp >= 0 && stamp <= today.DayNumber
                && stamp == Math.Truncate(stamp))
                earned[badge.Days] = DateOnly.FromDayNumber((int)stamp);
        return new(streak, ReadStreakOptions(db, tx), earned);
    }

    // Only local food additions call this. Commit the first-earned day alongside
    // the log so a failed transaction can never award a badge. The celebration
    // itself is transient and never enters a backup or a synced diary.
    private void CommitFoodLog(SqliteTransaction tx, DateOnly day, int added)
    {
        var db = tx.Connection!;
        StreakCelebration? celebration = null;
        if (added > 0 && day == PlanDay())
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT count(*) FROM entries WHERE day = $day;";
            cmd.Parameters.AddWithValue("$day", DayKey(day));
            if (cmd.ExecuteScalar() is long count && count == added)
            {
                var earned = new Dictionary<int, DateOnly>();
                var streak = ReadStreak(db, tx, day, earned);
                foreach (var (days, date) in earned)
                {
                    var badge = StreakBadge.For(days)!;
                    if (ReadNumberSetting(db, tx, badge.Key) != null) continue;
                    WriteNumberSetting(db, tx, badge.Key, date.DayNumber);
                    if (date == day && streak.Current == days &&
                        ReadStreakOptions(db, tx) is { Visible: true, Celebrate: true } options)
                        celebration = new(badge, day, options.Confetti, Volatile.Read(ref swapGeneration));
                }
            }
        }
        tx.Commit();
        if (celebration != null) Interlocked.Exchange(ref pendingCelebration, celebration);
    }

    internal StreakCelebration? TakeStreakCelebration(DateOnly today, DiaryStreak? streak, bool loggedToday)
    {
        var next = Interlocked.Exchange(ref pendingCelebration, null);
        return next != null && next.Day == today && loggedToday && next.Badge.Days == streak?.Current
            && next.Generation == Volatile.Read(ref swapGeneration) ? next : null;
    }
}
