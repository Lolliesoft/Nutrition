namespace CalorieContext.Mobile;

internal sealed record DatedActivityGoals(DateOnly Start, ActivityGoals Daily);

// The undated settings from older installations are the only known goals before
// the first change. Weekly workout goals and the calorie allowance stay global.
internal sealed record ActivityGoalHistory(ActivityGoals Baseline, DatedActivityGoals[] Changes)
{
    internal ActivityGoals On(DateOnly day)
    {
        var daily = Changes.LastOrDefault(change => change.Start <= day)?.Daily;
        return daily == null ? Baseline : daily with { Weekly = Baseline.Weekly, Allowance = Baseline.Allowance };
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
