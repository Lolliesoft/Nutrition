using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// Device-local delivery receipts contain a date per type, never measurements,
// account names, Health Connect records or anything included in diary exports.
internal static class MovementAwards
{
    private sealed class AwardOverlay : Grid { }

    internal static bool Close(ContentPage owner)
    {
        if (owner.Content is not Grid host || host.Children.OfType<AwardOverlay>().FirstOrDefault() is not { } overlay)
            return false;
        host.Remove(overlay);
        return true;
    }

    private static void Show(ContentPage owner, GoalResult[] results, string? name, DateOnly day)
    {
        if (owner.Content is not Grid host || host.Children.OfType<AwardOverlay>().Any()) return;
        var panel = GoalResultPage.Celebration(results, name, () =>
        {
            Close(owner);
            return Task.CompletedTask;
        });
        var overlay = new AwardOverlay
        {
            ZIndex = 200, BackgroundColor = Color.FromArgb("#88071321"), Padding = 10,
            Children = { new ScrollView { Content = panel, MaximumWidthRequest = 520, VerticalOptions = LayoutOptions.Center } }
        };
        overlay.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => Close(owner)) });
        Grid.SetRowSpan(overlay, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(overlay, Math.Max(1, host.ColumnDefinitions.Count));
        host.Add(overlay);
        foreach (var result in results) Record(result, day);
        SemanticScreenReader.Default.Announce(string.Join(" ", results.Select(r => r.Detail)));
    }

    private static string Key(GoalResult result) => $"goal.shown.{result.Icon}.{result.Stage}";
    internal static bool Due(GoalResult result, DateOnly day) =>
        GoalCelebrations.Due(result, day, Preferences.Default.Get(Key(result), 0));
    internal static void Record(GoalResult result, DateOnly day) =>
        Preferences.Default.Set(Key(result), day.DayNumber);

    // Only consume readings the owning screen already requested. Never turn on
    // Health Connect or ask for another permission to award a badge.
    internal static async Task CheckAsync(ContentPage owner, DiaryStore diary, DateOnly day,
        IEnumerable<HealthRead> readings, Func<bool> current, ActivityGoals? goals = null,
        SavedActivityDay? saved = null, string? name = null)
    {
        bool Ready() => day == DailyNavigation.Today && owner.Navigation.NavigationStack.LastOrDefault() == owner &&
            owner.Navigation.ModalStack.Count == 0 && current();
        if (!Ready() || (!CelebrationSettingsPage.Activity && !CelebrationSettingsPage.Sleep)) return;
        var live = readings.Where(r => r.State == HealthReadState.Available && r.Value != null &&
            r.Info.Metric is HealthMeasure.Steps or HealthMeasure.Distance or HealthMeasure.ActiveEnergy or HealthMeasure.Sleep).ToArray();
        if (live.Length == 0 && saved == null) return;
        try
        {
            goals ??= await Task.Run(() => diary.ReadActivityGoals(day));
            if (!Ready()) return;
            var earned = GoalCelebrations.Daily(day, day, goals, live).ToList();
            if (goals.Allowance?.UseSavedWorkouts == true)
                earned.RemoveAll(r => r.Icon == GoalIcon.Energy);
            if (saved != null && CelebrationSettingsPage.Activity)
            {
                bool preferSaved = goals.Allowance?.UseSavedWorkouts ??
                    !live.Any(r => r.Info.Metric == HealthMeasure.ActiveEnergy);
                if (preferSaved && goals.ActiveKcal.HasValue && saved.CompleteKcal is double active)
                {
                    var energy = HealthMeasureInfo.Activity.Single(info => info.Metric == HealthMeasure.ActiveEnergy);
                    earned.AddRange(GoalCelebrations.Daily(day, day, goals,
                        [new HealthRead(energy, HealthReadState.Available, new HealthValue(active * 1000, []))]));
                }
                if (goals.Weekly != null)
                {
                    var week = await Task.Run(() =>
                    {
                        var entries = diary.ReadWorkoutHistory(day.AddDays(-6), day).Entries;
                        var samples = entries.Select(e => new WorkoutSample(e.Activity.Day, e.Activity.Minutes,
                            e.Category == "Running", e.Details?.Metres));
                        return WorkoutPerformance.Create(day, samples, new ActivityGoalHistory(goals, [])).Current;
                    });
                    earned.AddRange(GoalCelebrations.Weekly(week, day));
                }
            }
            if (earned.Count == 0 || !Ready() || !earned.Any(r => Due(r, day))) return;
            name ??= await Task.Run(() => diary.ReadProfileSettings().Goals.FirstName);
            if (!Ready()) return;
            var fresh = earned.DistinctBy(r => r.Icon)
                .Where(r => (r.Icon == GoalIcon.Sleep ? CelebrationSettingsPage.Sleep : CelebrationSettingsPage.Activity)
                    && Due(r, day)).ToArray();
            if (fresh.Length == 0) return;
            Show(owner, fresh, name, day);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            // Awards are optional. A failed profile read must not clear a successful sync.
        }
    }
}
