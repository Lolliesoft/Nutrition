namespace CalorieContext.Mobile;

internal enum GoalIcon { Weight, Milestone, Reached, Steps, Distance, Energy, Sleep, Minutes, Sessions, Running, Combined }

internal sealed record GoalResult(GoalIcon Icon, string Title, string Detail, string Value, string Target,
    double? Progress = null, int Stage = 0)
{
    internal string Heading(string? name) => string.IsNullOrWhiteSpace(name) ? Title + "!" : $"{Title}, {name.Trim()}!";
    internal bool Weekly => Icon is GoalIcon.Minutes or GoalIcon.Sessions or GoalIcon.Running;
}

internal static class GoalCelebrations
{
    // Only compare actual, consecutive latest weights. An edit can replace today's entry.
    internal static GoalResult? Weight(WeightChange change, DateOnly today)
    {
        var (before, after, direction, _) = change;
        if (before.Current is not { } previous || after.Current is not { } current ||
            current.Day != today || previous.Day > current.Day ||
            after.Settings.TargetKg is not double target || before.Settings.TargetKg != target ||
            after.Settings.BaselineKg is not double start || Math.Abs(start - target) < 0.00001) return null;
        var unit = after.Unit;
        double from = previous.AmountIn(WeightUnit.Kilograms), to = current.AmountIn(WeightUnit.Kilograms);
        int sign = target > start ? 1 : -1;
        if (direction != (sign == 1 ? WeightGoal.Gain : WeightGoal.Lose) ||
            (target - from) * sign < 0.00001 || (to - from) * sign < 0.00001 ||
            previous.Format(unit) == current.Format(unit)) return null;
        bool reached = (target - to) * sign < 0.00001;
        // A large overshoot isn't progress. Never reward going farther beyond the target.
        if (Math.Abs(to - target) >= Math.Abs(from - target)) return null;
        double fraction = reached ? 1 : after.GoalFraction ?? 0;
        int level = (int)Math.Floor(fraction * 4 + 1e-8);
        int crossed = level > Math.Floor((before.GoalFraction ?? 0) * 4 + 1e-8) ? level * 25 : 0;
        string Format(double kg) => new WeightCheckIn(default, kg, WeightUnit.Kilograms).Format(unit);
        string closer = Format(Math.Abs(from - to));
        return new(reached ? GoalIcon.Reached : crossed > 0 ? GoalIcon.Milestone : GoalIcon.Weight,
            reached ? "You did it" : "Keep going",
            reached ? $"You reached your goal of {after.TargetText}!" :
                crossed > 0 ? $"You reached the {crossed}% milestone!" : $"You’re {closer} closer to your goal.",
            $"{previous.Format(unit)} → {current.Format(unit)}",
            $"Start {Format(start)}   ·   Goal {after.TargetText}", fraction, crossed);
    }

    internal static IEnumerable<GoalResult> Daily(DateOnly day, DateOnly today, ActivityGoals goals,
        IEnumerable<HealthRead> readings)
    {
        if (day != today || !goals.IsValid) yield break;
        foreach (var row in readings.DistinctBy(r => r.Info.Metric))
        {
            var metric = row.Info.Metric;
            if (row.State != HealthReadState.Available || row.Value is not { Number: var value } ||
                !double.IsFinite(value) || goals.Goal(metric) is not double target || value < target ||
                (metric == HealthMeasure.Sleep && value > TimeSpan.FromDays(1).TotalMilliseconds)) continue;
            var (icon, label, unit) = metric switch
            {
                HealthMeasure.Steps => (GoalIcon.Steps, "step", " steps"),
                HealthMeasure.Distance => (GoalIcon.Distance, "distance", ""),
                HealthMeasure.ActiveEnergy => (GoalIcon.Energy, "active calorie", ""),
                HealthMeasure.Sleep => (GoalIcon.Sleep, "sleep", " of sleep"),
                _ => throw new InvalidOperationException("Unsupported activity goal.")
            };
            bool sleep = icon == GoalIcon.Sleep;
            yield return new(icon, sleep ? "Sleep goal met" : "You did it",
                sleep ? "You met your sleep goal last night." : $"You reached your {label} goal today.",
                ActivityGoals.Format(metric, value) + unit,
                (sleep ? "Last night’s goal" : "Today’s goal") + " · " + ActivityGoals.Format(metric, target)
                    + (icon == GoalIcon.Steps ? unit : ""));
        }
    }

    internal static IEnumerable<GoalResult> Weekly(WorkoutWeek week, DateOnly today)
    {
        if (week.End != today || week.Goals is not { IsValid: true } goals) yield break;
        if (week.Minutes >= goals.Minutes)
            yield return new(GoalIcon.Minutes, "Great work", "You met your weekly activity goal.",
                $"{week.Minutes:0.##} active minutes", $"Goal · {goals.Minutes} min in 7 days");
        if (week.Sessions >= goals.Sessions)
            yield return new(GoalIcon.Sessions, "Great work", "You met your weekly workout goal.",
                $"{week.Sessions} {(week.Sessions == 1 ? "workout" : "workouts")}",
                $"Goal · {goals.Sessions} {(goals.Sessions == 1 ? "workout" : "workouts")} in 7 days");
        if (week.Kilometres >= goals.RunningKm)
            yield return new(GoalIcon.Running, "Great work", "You met your weekly running goal.",
                $"{week.Kilometres:0.##} km recorded", $"Goal · {goals.RunningKm:0.##} km in 7 days");
    }

    // A rolling seven-day window can remain over the goal for days after one workout.
    internal static bool Due(GoalResult result, DateOnly today, int lastDay) =>
        (long)today.DayNumber - lastDay >= (result.Weekly ? 7 : 1);
}
