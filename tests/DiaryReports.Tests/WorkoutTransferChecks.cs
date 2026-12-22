using CalorieContext.Core;
using CalorieContext.Mobile;
using NutritionDiary.Wpf;

internal static partial class AndroidDiaryTransferChecks
{
    private static void CheckWorkoutRoundTrip(string directory)
    {
        var day = new DateOnly(2026, 12, 13);
        var now = new DateTimeOffset(2026, 12, 13, 19, 0, 0, TimeSpan.Zero);
        var phone = new DiaryStore(Path.Combine(directory, "activity-library.sqlite"));
        var weight = new WeightCheckIn(day.AddDays(-1), 78, WeightUnit.Kilograms);
        phone.SaveWeight(weight);
        var hockey = ActivityCalories.Paces.Single(p => p.Code == "15362");
        var estimate = ActivityCalories.Estimate(hockey.Met, weight, 45);
        phone.SaveActivity(new(0, day, hockey.Name, 45) { Energy = estimate });
        phone.SaveActivity(new(0, day, "Rink drills", 15) { Energy = new(72, "manual-active") });
        phone.SetActivityFavorite(hockey.Sport, true);
        phone.SetActivityFavorite("Rink drills", true, manual: true);
        var run = new ConnectedWorkout("test-run", new HealthSource("sample.watch", "Sample watch"),
            "Running", now.AddHours(-2), now.AddHours(-1));
        Check(phone.TryImportWorkout(day, run, null, TimeZoneInfo.Utc, now,
            new WorkoutDetails("Sample watch", "Running", 7500, 413, 125)), "Save a watch run.");

        // The food-only file never carries activities. The encrypted exchange carries diary
        // values and stable IDs. Watch measurements and stars are local to the Android diary.
        Check(!phone.ReadDiaryTransfer(day, day).HasContents, "Keep activity details out of a food-only export.");
        const string passphrase = "Workout round trip test";
        var sent = ReadLocked(Protect(phone.ReadDiaryTransfer(day, day, includeDailyDetails: true),
            DiaryTransferSource.Android, passphrase)).Unlock(DiaryTransferSource.Android, passphrase);
        Check(sent.Activities.Length == 3 &&
              sent.Activities.Single(s => s.Value?.Name == "Running").Value!.Energy == null &&
              sent.Activities.Single(s => s.Value?.Name == hockey.Name).Value!.Energy == estimate,
            "Only the recorded estimate travels with the exercise. Do not convert watch readings to estimates.");
        string windowsPath = Path.Combine(directory, "workout-desktop.sqlite");
        using var windows = Open(windowsPath);
        CreateWindowsTables(windows);
        AndroidDiaryImport.CreateTable(windows);
        var desktop = new AndroidDiaryImport(windowsPath);
        var choices = desktop.PreviewTransfer(sent).Activities
            .ToDictionary(c => c.Incoming.Id, c => new ActivityDiaryChoice(c, true));
        Equal(3, desktop.Apply(sent, Ids(sent), activityChoices: choices).ActivitiesUpdated,
            "Windows imports all three activity types.");
        Equal(0, desktop.PreviewTransfer(sent).Activities.Length, "No repeats after the first review.");

        using var archive = new MemoryStream();
        var summary = phone.StageVerifiedBackup(archive, directory, now);
        Check(summary is { Activities: 3, ActivityFavorites: 2, LinkedWorkouts: 1 } &&
              summary.LatestDiaryDay == day, "Check-in-only backup counts and latest day.");
        using var backup = DiaryStore.PrepareAndroidBackup(archive, directory);
        var restored = new DiaryStore(Path.Combine(directory, "workout-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, directory, null);
        var returned = ReadLocked(Protect(desktop.ReadForExport(day, day), DiaryTransferSource.Windows, passphrase))
            .Unlock(DiaryTransferSource.Windows, passphrase);
        using var review = WindowsBackup.FromDiaryTransfer(returned);
        Check(returned.Activities.Length == 3 && restored.PreviewImport(review).ActivityChanges.Count == 0,
            "A Windows return after an Android restore keeps all three identities, calories and estimate metadata.");
        var checkIns = restored.ReadCheckInDay(day);
        Check(checkIns.Workouts.Single(w => w.Key == run.Key).ActiveKcal == 413 &&
              checkIns.EstimateWeight == weight && restored.SavedWorkouts([run]).Contains(run.Key),
            "Restore the linked watch reading, duplicate protection and dated weight.");
        var (recent, favorites, manual) = restored.ReadActivityShortcuts(day);
        var shortcuts = new ActivityLibrary(recent, favorites, manual).Shortcuts();
        Check(shortcuts.Length == 3 && shortcuts.Single(c => c.Name == hockey.Sport) is
                { Favorite: true, Minutes: 45, Pace.Code: "15362" } &&
              shortcuts.Single(c => c.Name == "Rink drills") is { Favorite: true, Minutes: 15, Pace: null } &&
              shortcuts.Single(c => c.Name == "Running") is { Minutes: 60, Pace: null } &&
              restored.ReadActivityShortcuts(day.AddDays(-1)).Recent.Length == 0,
            "Restore distinct shortcut kinds, duration and pace without suggesting future sessions.");
        Console.WriteLine("Workout backup, restored shortcuts and Android–Windows round trip passed.");
    }
}
