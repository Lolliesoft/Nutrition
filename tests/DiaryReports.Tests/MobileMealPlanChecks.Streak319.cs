using CalorieContext.Mobile;

internal static partial class MobileMealPlanChecks
{
    private static void CheckStreakAchievements(string folder, DateOnly day)
    {
        var dates = Enumerable.Range(0, 100).Select(day.AddDays).ToArray();
        var first = new Dictionary<int, DateOnly>();
        var consecutive = DiaryStreak.FromOrderedDays(dates.SelectMany(d => new[] { d, d }), dates[^1], first);
        Require(consecutive == new DiaryStreak(100, 100) && first.Keys.SequenceEqual([3, 7, 14, 30, 100])
            && first.All(pair => pair.Value == dates[pair.Key - 1]),
            "Milestones count unique consecutive food dates once, including across year boundaries.");

        var path = Path.Combine(folder, "streak319.sqlite");
        var today = day;
        var diary = new DiaryStore(path) { PlanDay = () => today };
        DiaryEntry Food(DateOnly date) => new(0, date, "Lunch", "Manual entry", 100, null, new(170, 2, 30, 4));
        StreakCelebration? Take() => diary.TakeStreakCelebration(today, diary.ReadStreakHistory().Streak, diary.ReadDay(today).Count > 0);
        diary.Save(Food(day.AddDays(-2)));
        diary.Save(Food(day.AddDays(-1)));
        diary.Save(Food(day), EntryDestination.Draft);
        diary.SaveWater(new(0, day, 250, 720));
        Require(Take() == null && diary.ReadStreakHistory().Earned.Count == 0, "Plans and hydration do not earn a diary badge.");
        diary.Save(Food(day));
        diary.Save(Food(day));
        Require(Take() is { Badge.Days: 3, Confetti: true } && Take() == null,
            "One celebration per new milestone, including manual logs and a second food before the Dashboard opens.");
        diary.SaveStreakOptions(new(true, true, false));
        for (int i = 1; i <= 4; i++)
        {
            today = day.AddDays(i);
            diary.CopyDayFoods(day, today);
        }
        Require(Take() is { Badge.Days: 7, Confetti: false }, "Multi-food logs qualify once and respect reduced celebration settings.");
        using var saved = new MemoryStream();
        diary.ExportBackup(saved, folder, DateTimeOffset.UtcNow);
        for (int i = 5; i <= 11; i++) diary.Save(Food(today = day.AddDays(i)));
        Require(diary.ReadStreakHistory().Earned.ContainsKey(14), "Two-week badge recorded before leaving Foods.");
        saved.Position = 0;
        using var preview = DiaryStore.PrepareAndroidBackup(saved, folder);
        diary.RestoreAndroidBackup(preview, folder, backup => backup.CopyTo(Stream.Null));
        Require(diary.TakeStreakCelebration(today, new DiaryStreak(14, 14), true) == null, "Restore invalidates unsent celebrations.");
        var reopened = new DiaryStore(path) { PlanDay = () => today };
        var history = reopened.ReadStreakHistory();
        Require(history.Options == new StreakOptions(true, true, false) && history.Streak == new DiaryStreak(0, 7)
            && history.Earned.Count == 2 && history.Earned[3] == day && history.Earned[7] == day.AddDays(4),
            "An Android backup preserves badges, first-earned dates and options across a break.");
        diary.Save(Food(today.AddDays(-2)));
        diary.Save(Food(today.AddDays(-1)));
        diary.Save(Food(today));
        Require(Take() == null, "Starting a fresh streak does not replay a badge.");
        diary.SaveStreakOptions(new(true, false, true));
        for (int i = 0; i < 11; i++) diary.Save(Food(today = today.AddDays(1)));
        Require(Take() == null && diary.ReadStreakHistory().Earned.ContainsKey(14), "Turning celebrations off keeps badge history.");

        // Represent a pre-upgrade diary with existing food dates but no award keys.
        string legacyPath = Path.Combine(folder, "streak-existing319.sqlite");
        var legacy = new DiaryStore(legacyPath) { PlanDay = () => day.AddDays(1) };
        for (int i = -2; i <= 0; i++) legacy.Save(Food(day.AddDays(i)));
        today = day;
        diary = new DiaryStore(legacyPath) { PlanDay = () => today };
        Require(diary.ReadStreakHistory().Earned[3] == day && Take() == null,
            "An existing milestone is visible without an automatic celebration on first open.");
        diary.Save(Food(today));
        Require(Take() == null, "Adding to an existing date never triggers a retrospective celebration.");
        diary.SaveStreakOptions(new(false, true, true));
        for (int i = 1; i <= 4; i++) diary.Save(Food(today = day.AddDays(i)));
        Require(Take() == null && diary.ReadStreakHistory().Earned.ContainsKey(7),
            "Hiding the streak suppresses celebrations even when the celebration option is on.");
        Console.WriteLine("Android v0.7.319 streak badges, local logging, one-time celebrations, preferences and backup restore passed.");
    }
}
