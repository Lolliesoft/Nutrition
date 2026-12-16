namespace CalorieContext.Mobile;

internal sealed record WeightMilestones(string Next, string Remaining, string Outlook, DateOnly? Estimate = null)
{
    // Use one observation per recorded date and fit the slope over actual elapsed days.
    // Ignore future entries and never extrapolate from just two measurements.
    internal static WeightMilestones? Describe(BodyProfileStatus body, IReadOnlyList<WeightCheckIn> recent, DateOnly today)
    {
        if (body.Settings.TargetKg is not double target || body.Settings.BaselineKg is not double start ||
            body.Current is not { } latest || latest.Day > today || body.GoalFraction is not double progress)
            return null;
        double current = latest.AmountIn(WeightUnit.Kilograms);
        string Format(double kg) => new WeightCheckIn(default, kg, WeightUnit.Kilograms).Format(body.Unit);
        var distance = Math.Abs(current - target);
        if (Math.Abs(start - target) < .00001)
            return new("Weight maintenance", distance < .00001 ? "At target" : $"{Format(distance)} from target",
                "Track your check-ins against your maintenance weight.");
        if (progress >= 1 || distance < .00001)
            return new("Goal reached", Format(target), "Your latest check-in reached your target.");
        int quarter = Math.Clamp((int)Math.Floor(progress * 4 + .0000001) + 1, 1, 4);
        double next = start + (target - start) * quarter / 4;
        var heading = $"Next milestone · {quarter * 25}% · {Format(next)}";
        var remaining = $"{Format(distance)} to goal";
        var points = recent.Where(p => p.Day <= today && today.DayNumber - p.Day.DayNumber < 28)
            .OrderBy(p => p.Day).ToArray();
        if (today.DayNumber - latest.Day.DayNumber > 7)
            return new(heading, remaining, "Add a recent check-in for an estimate.");
        if (points.Length < 3 || points[^1].Day.DayNumber - points[0].Day.DayNumber < 7)
            return new(heading, remaining, "An estimate needs 3 weigh-ins spanning at least 7 days in the last 4 weeks.");
        double meanDay = points.Average(p => (double)p.Day.DayNumber);
        double meanWeight = points.Average(p => p.AmountIn(WeightUnit.Kilograms));
        double rate = points.Sum(p => (p.Day.DayNumber - meanDay) * (p.AmountIn(WeightUnit.Kilograms) - meanWeight))
            / points.Sum(p => Math.Pow(p.Day.DayNumber - meanDay, 2));
        double days = (target - current) / rate;
        if (!(days > 0) || !double.IsFinite(days))
            return new(heading, remaining, "The recent trend is flat or moving away from your goal.");
        if (days > 730 || days > DateOnly.MaxValue.DayNumber - latest.Day.DayNumber)
            return new(heading, remaining, "The trend is too gradual to estimate a date.");
        var estimate = latest.Day.AddDays((int)Math.Ceiling(days));
        if (estimate <= today)
            return new(heading, remaining, "Add a current check-in for a new estimate.");
        return new(heading, remaining, $"Estimated goal · {estimate:MMM d, yyyy}\nIf your recent trend continues · {points.Length} weigh-ins", estimate);
    }
}
