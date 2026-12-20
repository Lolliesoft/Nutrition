namespace CalorieContext.Mobile;

internal sealed record DatedActivityGoals(DateOnly Start, ActivityGoals Daily);

internal sealed record DatedAllowance(DateOnly Start, ActivityAllowance? Rule);

internal sealed record DatedWorkoutGoals(DateOnly Start, WeeklyWorkoutGoals? Weekly);

// The undated settings from older installations are the only known goals before
// the first change. The optional calorie allowance still applies immediately.
internal sealed record ActivityGoalHistory(ActivityGoals Baseline, DatedActivityGoals[] Changes)
{
    internal DatedAllowance[] Allowances { get; init; } = [];
    internal DatedAllowance? AllowanceChange(DateOnly day) => Allowances.LastOrDefault(row => row.Start <= day);
    internal DatedWorkoutGoals[] Workouts { get; init; } = [];
    internal IEnumerable<DateOnly> Dates => Changes.Select(c => c.Start).Union(Workouts.Select(c => c.Start)).Order();

    // A workout week is the seven days ending on the selected day. A cleared goal
    // is a dated entry with a null value, distinct from having no changes yet.
    internal WeeklyWorkoutGoals? WeeklyOn(DateOnly end) =>
        Workouts.LastOrDefault(w => w.Start <= end) is { } change ? change.Weekly : Baseline.Weekly;

    internal ActivityGoals On(DateOnly day)
    {
        var daily = Changes.LastOrDefault(change => change.Start <= day)?.Daily ?? Baseline;
        return daily with { Weekly = WeeklyOn(day), Allowance = AllowanceChange(day) is { } change ? change.Rule : Baseline.Allowance };
    }

    internal double? Goal(DateOnly day, HealthMeasure metric) => On(day).Goal(metric);

    internal string Summary(HealthMeasure metric, IEnumerable<(DateOnly Day, double? Amount)> readings)
    {
        var days = readings.Select(r => (r.Amount, Target: Goal(r.Day, metric))).ToArray();
        var targets = days.Select(d => d.Target).Distinct().ToArray();
        if (!targets.Any(t => t.HasValue)) return "";
        var compared = days.Where(d => d.Target.HasValue && d.Amount.HasValue).ToArray();
        string label = targets.Length == 1
            ? $"Goal {ActivityGoals.Format(metric, targets[0]!.Value)}"
            : "Goals varied by date";
        if (compared.Length == 0) return $"{label} · No matching readings";
        int met = compared.Count(d => d.Amount >= d.Target);
        return $"{label} · Met {met} of {compared.Length} {(compared.Length == 1 ? "day" : "days")}";
    }
}
