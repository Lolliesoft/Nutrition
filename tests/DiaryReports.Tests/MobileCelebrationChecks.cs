using CalorieContext.Mobile;

internal static class MobileCelebrationChecks
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    internal static void Run()
    {
        CheckWeights();
        CheckDaily();
        CheckWeekly();
        Console.WriteLine("Android goal celebrations passed for weight milestones, connected readings, weekly goals and cooldowns.");
    }

    private static void CheckWeights()
    {
        var settings = new BodyProfile(WeightUnit: WeightUnit.Kilograms, TargetKg: 70, BaselineKg: 80);
        WeightChange Change(double from, double to) => new(
            new(settings, new(Today.AddDays(-1), from, WeightUnit.Kilograms)),
            new(settings, new(Today, to, WeightUnit.Kilograms)), WeightGoal.Lose, "Sam");
        static GoalResult? Result(WeightChange change) => GoalCelebrations.Weight(change, Today);

        var step = Change(80, 79);
        var pounds = step.Before.Current!.AmountIn(WeightUnit.Pounds);
        var mixed = step with { Before = new(settings, new(Today, pounds, WeightUnit.Pounds)) };
        var progress = Result(mixed)!;
        Require(progress is { Icon: GoalIcon.Weight, Stage: 0, Value: "80 kg → 79 kg" } &&
            progress.Detail.Contains("1 kg") && progress.Progress is > .099 and < .101,
            "Same-day edits compare mixed units using the preferred display unit.");
        Require(progress.Heading("  Sam  ") == $"{progress.Title}, Sam!" &&
            progress.Heading(null) == progress.Title + "!" && progress.Heading("   ") == progress.Heading(null),
            "Names are optional and trimmed without a dangling comma.");
        Require(Result(Change(80, 77.5)) is { Icon: GoalIcon.Milestone, Stage: 25 } &&
            Result(Change(76, 75)) is { Icon: GoalIcon.Milestone, Stage: 50 } &&
            Result(Change(80, 72.5)) is { Icon: GoalIcon.Milestone, Stage: 75 } &&
            Result(Change(72.5, 72)) is { Icon: GoalIcon.Weight, Stage: 0 },
            "Only the highest newly crossed milestone is celebrated.");
        Require(Result(Change(76, 74)) is { Progress: 0.6, Detail: "You reached the 50% milestone!" },
            "A leap past halfway shows the milestone separately from actual progress.");
        Require(Result(Change(71, 70)) is { Icon: GoalIcon.Reached, Progress: 1, Stage: 100 } &&
            Result(Change(71, 69.9))?.Icon == GoalIcon.Reached && Result(Change(71, 68)) is null &&
            Result(Change(70, 69)) is null && Result(Change(69, 68)) is null,
            "Recognize reaching or narrowly crossing the goal, never moving farther beyond it.");
        Require(Result(Change(79, 79)) is null && Result(Change(79, 78.999)) is null &&
            Result(Change(79, 80)) is null && Result(step with { Goal = WeightGoal.Maintain }) is null &&
            Result(step with { Goal = WeightGoal.Gain }) is null && Result(step with { Goal = null }) is null,
            "Unchanged displayed weight, moving away, and unrelated goals stay quiet.");
        Require(Result(step with { Before = new(settings, null) }) is null &&
            Result(step with { After = new(settings with { TargetKg = 73 }, step.After.Current) }) is null &&
            GoalCelebrations.Weight(step, Today.AddDays(1)) is null,
            "First entries, changed targets and historical check-ins cannot trigger a celebration.");
        settings = settings with { TargetKg = 90 };
        Require(Result(Change(81, 85) with { Goal = WeightGoal.Gain }) is { Stage: 50 } &&
            Result(Change(89, 90) with { Goal = WeightGoal.Gain })?.Icon == GoalIcon.Reached &&
            Result(Change(83, 82) with { Goal = WeightGoal.Gain }) is null,
            "Weight gain uses the direction of the saved goal.");
    }

    private static void CheckDaily()
    {
        var goals = new ActivityGoals(8000, 5, 350, 450);
        static HealthRead Read(HealthMeasure metric, double raw) =>
            new(HealthMeasureInfo.All.Single(i => i.Metric == metric), HealthReadState.Available, new(raw, []));
        HealthRead[] rows = [Read(HealthMeasure.Steps, 8100), Read(HealthMeasure.Distance, 5000),
            Read(HealthMeasure.ActiveEnergy, 350_000), Read(HealthMeasure.Sleep, 450 * 60_000)];
        var results = GoalCelebrations.Daily(Today, Today, goals, [.. rows, rows[0], Read(HealthMeasure.Weight, 80_000)])
            .ToDictionary(r => r.Icon);
        Require(results.Count == 4 && results[GoalIcon.Steps].Value == "8,100 steps" &&
            results[GoalIcon.Distance].Value == "5 km" && results[GoalIcon.Energy].Value == "350 kcal" &&
            results[GoalIcon.Sleep].Value.Contains("7 h 30 min"),
            "Count each configured metric once and convert metres, small calories and milliseconds.");
        Require(!GoalCelebrations.Daily(Today, Today, goals, [Read(HealthMeasure.Steps, 7999),
            Read(HealthMeasure.Distance, 4999.9), Read(HealthMeasure.ActiveEnergy, 349_999),
            Read(HealthMeasure.Sleep, 450 * 60_000 - 1)]).Any(), "Compare raw values before rounding for display.");
        Require(!GoalCelebrations.Daily(Today, Today, goals, [rows[0] with { State = HealthReadState.NoPermission },
            rows[1] with { State = HealthReadState.Empty }, rows[2] with { State = HealthReadState.Failed },
            rows[3] with { Value = null }]).Any() &&
            !GoalCelebrations.Daily(Today, Today, goals, [Read(HealthMeasure.Steps, double.PositiveInfinity),
                Read(HealthMeasure.Distance, double.NaN)]).Any(), "Unavailable and non-finite readings are ignored.");
        Require(!GoalCelebrations.Daily(Today.AddDays(-1), Today, goals, rows).Any() &&
            !GoalCelebrations.Daily(Today, Today, new(), rows).Any() &&
            !GoalCelebrations.Daily(Today, Today, goals with { Steps = 0 }, rows).Any(),
            "Only today's readings and valid, configured goals count.");
        var steps = results[GoalIcon.Steps];
        Require(!steps.Weekly && !GoalCelebrations.Due(steps, Today, Today.DayNumber) &&
            GoalCelebrations.Due(steps, Today, Today.DayNumber - 1), "Daily celebrations reset on the next day.");
    }

    private static void CheckWeekly()
    {
        var week = new WorkoutWeek(Today, 3, 4, 150, 5.5, 0, new(150, 3, 5.5));
        var results = GoalCelebrations.Weekly(week, Today).ToDictionary(r => r.Icon);
        Require(results.Count == 3 && results[GoalIcon.Minutes].Value.Contains("150") &&
            results[GoalIcon.Sessions].Value == "4 workouts" && results[GoalIcon.Running].Value.Contains("5.5 km"),
            "Active minutes, workouts and running distance can independently meet their rolling goals.");
        Require(GoalCelebrations.Weekly(week with { Goals = new(null, 1, null), Sessions = 1 }, Today).Single()
            is { Icon: GoalIcon.Sessions, Value: "1 workout" }, "A single configured goal uses singular wording.");
        Require(!GoalCelebrations.Weekly(week with { Sessions = 2, Minutes = 149.9, Kilometres = 5.4, UnknownRuns = 1 }, Today).Any() &&
            !GoalCelebrations.Weekly(week with { Goals = null }, Today).Any() &&
            !GoalCelebrations.Weekly(week with { Goals = new(0, 3, 5) }, Today).Any() &&
            !GoalCelebrations.Weekly(week, Today.AddDays(1)).Any(), "Incomplete or historical weeks cannot invent goals.");
        Require(results.Values.All(r => r.Weekly && !GoalCelebrations.Due(r, Today, Today.DayNumber - 6) &&
            GoalCelebrations.Due(r, Today, Today.DayNumber - 7) && GoalCelebrations.Due(r, Today, 0)),
            "A rolling week requires seven days before the next celebration.");
    }

    private static void Require(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
