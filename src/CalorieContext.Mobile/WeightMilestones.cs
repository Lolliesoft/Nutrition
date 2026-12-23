namespace CalorieContext.Mobile;

internal sealed record WeightMilestone(int Percent, string Weight, bool Reached, bool Next, DateOnly? Estimate)
{
    public string Label => $"{Percent}% · {Weight}";
    public string Status => Reached ? "Reached" : Estimate is DateOnly day ? $"Est. {day:MMM d, yyyy}" : Next ? "Next" : "Ahead";
}

internal sealed record WeightMilestones(string Next, string Remaining, string Outlook, DateOnly? Estimate = null)
{
    internal WeightMilestone[] Steps { get; init; } = [];
    internal string? Trend { get; init; }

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
        int reached = distance < .00001 ? 4 : Math.Min(4, (int)Math.Floor(progress * 4 + .0000001));
        double Milestone(int n) => n == 4 ? target : start + (target - start) * (n / 4d);
        WeightMilestone[] Steps(double? slope = null) => Enumerable.Range(1, 4)
            .Select(n => new WeightMilestone(n * 25, Format(Milestone(n)), n <= reached, n == reached + 1,
                n > reached && slope is double rate ? Project(Milestone(n), rate) : null))
            .ToArray();

        DateOnly? Project(double weight, double slope)
        {
            double days = (weight - current) / slope;
            if (!double.IsFinite(days) || days <= 0 || days > 730 || days > DateOnly.MaxValue.DayNumber - latest.Day.DayNumber)
                return null;
            var date = latest.Day.AddDays((int)Math.Ceiling(Math.Round(days, 9)));
            return date > today ? date : null;
        }

        if (reached == 4)
            return new("Goal reached", Format(target), "Your latest check-in reached your target.") { Steps = Steps() };
        var heading = $"Next milestone · {(reached + 1) * 25}% · {Format(Milestone(reached + 1))}";
        var remaining = $"{Format(distance)} to goal";
        WeightMilestones NoEstimate(string message) => new(heading, remaining, message) { Steps = Steps() };
        if (today.DayNumber - latest.Day.DayNumber > 7)
            return NoEstimate("Add a recent check-in for an estimate.");
        var points = recent.Where(p => p.Day < latest.Day && today.DayNumber - p.Day.DayNumber < 28)
            .GroupBy(p => p.Day).Select(day => day.Last()).OrderBy(p => p.Day).Append(latest).ToArray();
        if (points.Length < 3 || points[^1].Day.DayNumber - points[0].Day.DayNumber < 7)
            return NoEstimate("An estimate needs 3 weigh-ins spanning at least 7 days in the last 4 weeks.");
        double meanDay = points.Average(p => (double)p.Day.DayNumber);
        double meanWeight = points.Average(p => p.AmountIn(WeightUnit.Kilograms));
        double rate = points.Sum(p => (p.Day.DayNumber - meanDay) * (p.AmountIn(WeightUnit.Kilograms) - meanWeight))
            / points.Sum(p => Math.Pow(p.Day.DayNumber - meanDay, 2));
        if (!double.IsFinite(rate) || Math.Abs(rate) < 1e-9 || Math.Sign(rate) != Math.Sign(target - current))
            return NoEstimate("The recent trend is flat or moving away from your goal.");

        var steps = Steps(rate);
        var estimate = steps[^1].Estimate;
        var outlook = estimate.HasValue ? $"Estimated goal · {estimate:MMM d, yyyy} if this trend continues"
            : (target - current) / rate <= today.DayNumber - latest.Day.DayNumber
                ? "Add a current check-in for a new estimate." : "The goal is beyond the projection window.";
        return new(heading, remaining, outlook, estimate)
        {
            Steps = steps,
            Trend = $"Trending {(rate > 0 ? "up" : "down")} {Format(Math.Abs(rate * 7))} per week · " +
                $"{points.Length} check-ins, {points[0].Day:MMM d} – {latest.Day:MMM d}"
        };
    }
}
