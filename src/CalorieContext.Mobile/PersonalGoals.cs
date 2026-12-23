namespace CalorieContext.Mobile;

// The numeric values are persisted in the Android diary and its backups.
internal enum WeightGoal { Maintain = 0, Lose = 1, Gain = 2 }
internal enum ActivityLevel { Sedentary = 0, Light = 1, Moderate = 2, Active = 3, VeryActive = 4 }
internal enum TargetMethod { Recommended = 0, Customize = 1, Manual = 2 }

internal readonly record struct PersonalGoals(string? FirstName, int? Age, WeightGoal? Goal, ActivityLevel? Activity,
    bool UseEstimates, TargetMethod? Method = null)
{
    internal const int NameLimit = 50;
    internal bool IsValid => (FirstName is null || FirstName is { Length: > 0 and <= NameLimit } &&
            FirstName.Trim() == FirstName && !FirstName.Any(char.IsControl))
        && (Age is null or >= 1 and <= 120)
        && (Goal is null || Enum.IsDefined(Goal.Value))
        && (Activity is null || Enum.IsDefined(Activity.Value))
        && (Method is null || (Enum.IsDefined(Method.Value) && UseEstimates == (Method != TargetMethod.Manual)));

    // Older backups carry only UseEstimates. Never infer consent to replace their saved targets.
    internal PersonalGoals WithMethod(TargetMethod method) =>
        this with { Method = method, UseEstimates = method != TargetMethod.Manual };

    internal static string Label(WeightGoal goal) => goal switch
    {
        WeightGoal.Maintain => "Maintain weight",
        WeightGoal.Lose => "Lose weight",
        WeightGoal.Gain => "Gain weight",
        _ => throw new ArgumentOutOfRangeException(nameof(goal))
    };

    internal static (string Label, string Detail, double Factor) Level(ActivityLevel activity) => activity switch
    {
        ActivityLevel.Sedentary => ("Sedentary", "Mostly sitting, little exercise", 1.2),
        ActivityLevel.Light => ("Lightly active", "Light exercise 1–3 days a week", 1.375),
        ActivityLevel.Moderate => ("Moderately active", "Moderate exercise 3–5 days a week", 1.55),
        ActivityLevel.Active => ("Active", "Hard exercise 6–7 days a week", 1.725),
        ActivityLevel.VeryActive => ("Very active", "Hard training and a physical job", 1.9),
        _ => throw new ArgumentOutOfRangeException(nameof(activity))
    };

    internal string Summary => string.Join(" · ", new[] { FirstName, Age is int years ? $"Age {years}" : null,
        Goal is { } goal ? Label(goal) : null, Activity is { } level ? Level(level).Label : null }
        .Where(value => value is not null));
}

// A choice only starts a draft. A previous plan (or an imported set of targets) never
// doubles as the starting point for a new estimate, and Manual never inherits a suggestion.
internal sealed class TargetPlanOptions
{
    private readonly ProfileSettings answers;
    private readonly DiaryTargets saved;
    internal EnergyEstimate? Estimate { get; }
    internal string UnavailableReason { get; }

    internal TargetPlanOptions(ProfileSettings answers, BodyProfileStatus body, DiaryTargets saved)
    {
        this.answers = answers;
        this.saved = saved;
        Estimate = EnergyEstimate.Calculate(answers.Goals.WithMethod(TargetMethod.Recommended), body,
            answers.Advisor, out var reason);
        UnavailableReason = reason;
    }

    internal ProfileSettings Start(TargetMethod method)
    {
        var targets = method switch
        {
            TargetMethod.Manual => saved,
            TargetMethod.Recommended or TargetMethod.Customize =>
                Estimate?.Targets ?? throw new InvalidOperationException(UnavailableReason),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };
        return answers with { Goals = answers.Goals.WithMethod(method), Targets = targets,
            Split = method == TargetMethod.Manual ? answers.Split : null };
    }
}

internal sealed record EnergyEstimate(int Resting, int Maintenance, double Factor, int Adjustment, DiaryTargets Targets)
{
    internal string GoalStep => Adjustment switch
    {
        0 => "Your goal keeps the estimate at maintenance.",
        < 0 => $"Your weight loss goal subtracts {-Adjustment:N0} kcal/day from maintenance.",
        _ => $"Your weight gain goal adds {Adjustment:N0} kcal/day to maintenance."
    };

    // Adult resting energy estimate (Mifflin et al., 1990, PMID 2305711).
    // The activity factors, goal step and macro split are app defaults, separate from the equation.
    internal static EnergyEstimate? Calculate(PersonalGoals goals, BodyProfileStatus body,
        HealthAdvisorSettings advisor, out string message)
    {
        message = "";
        if (!goals.IsValid || !goals.UseEstimates)
            message = "Enter your own targets or leave them blank. Choose Recommended or Customize to use an estimate.";
        else if (goals.Age is < 20 or > 78)
            message = "General estimates are available for ages 20–78. Use your own targets or a care plan.";
        else if (advisor.Kidney.Enabled || advisor.Care.Conditions.HasFlag(CareCondition.Pku))
            message = "Use targets from your care team for this care plan. General macro suggestions are off.";
        else if (MissingAnswers(goals, body) is string missing)
            message = $"For an estimate, add your {missing}. You can also choose Manual.";
        else if (body.Bmi is null or < 18.5 || body.Settings.HeightCm is < 100 or > 250)
            message = "Check your measurements. Use manual targets or ask your care team for a personal plan.";
        if (message.Length != 0) return null;

        double kg = body.Current!.AmountIn(WeightUnit.Kilograms);
        double cm = body.Settings.HeightCm!.Value;
        var goal = goals.Goal!.Value;
        if (goal != WeightGoal.Maintain && body.Settings.TargetKg is double target)
        {
            if (goal == WeightGoal.Lose ? target >= kg : target <= kg)
                message = "Your target weight and goal point in different directions. Review your goal or use manual targets.";
            else if (target / Math.Pow(cm / 100, 2) < 18.5)
                message = "Check your target weight with your care team. General estimates are off for this goal.";
        }
        if (goal == WeightGoal.Lose && body.Bmi < 25)
            message = "For this weight and height, use a maintenance estimate or enter a target from your care team.";
        if (message.Length != 0) return null;

        double resting = 10 * kg + 6.25 * cm - 5 * goals.Age!.Value + (body.Settings.Sex == BodySex.Male ? 5 : -161);
        double factor = PersonalGoals.Level(goals.Activity!.Value).Factor;
        double maintenance = resting * factor;
        int adjustment = goal switch { WeightGoal.Lose => -300, WeightGoal.Gain => 300, _ => 0 };
        double calories = maintenance + adjustment;
        // Conservative bounds for automatic suggestions only. Never clamp a user's manual target.
        if (!double.IsFinite(calories) || calories < resting || calories is < 1500 or > 6000)
        {
            message = "This estimate falls outside the app’s automatic range. Review the answers or use manual targets.";
            return null;
        }
        int rounded = Round(calories);
        return new(Round(resting), Round(maintenance), factor, adjustment,
            new(rounded, Round(rounded * .20 / 4), Round(rounded * .50 / 4), Round(rounded * .30 / 9)));
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private static string? MissingAnswers(PersonalGoals goals, BodyProfileStatus body)
    {
        var missing = new List<string>();
        if (goals.Age is null) missing.Add("age");
        if (body.Settings.Sex is null) missing.Add("sex");
        if (body.Current is null) missing.Add("current weight");
        if (body.Settings.HeightCm is null) missing.Add("height");
        if (goals.Goal is null) missing.Add("weight goal");
        if (goals.Activity is null) missing.Add("activity level");
        return missing.Count switch
        {
            0 => null,
            1 => missing[0],
            _ => string.Join(", ", missing.Take(missing.Count - 1)) + " and " + missing[^1]
        };
    }

    internal static string? CareNotice(DiaryTargets targets, HealthAdvisorSettings advisor)
    {
        if (advisor.Kidney is { Enabled: true, ProteinMaximum: double limit } && targets.Protein > limit)
            return $"Your protein target exceeds the {limit:0.##} g daily maximum in your kidney care plan. Review it before saving.";
        if (advisor.MealCarbs is { Enabled: true, Target: double carbs } && targets.Carbs.HasValue)
            return $"Keep your separate {carbs:0.##} g carb target per meal or snack in mind. The plan shows a daily total.";
        return null;
    }
}

// Shared by the recommendation, setup review and saved profile. The numbers in the
// explanation come from the same draft or saved calculation as the visible value.
internal readonly record struct ProfileMetric(string Label, string Amount, string Title, string Explanation)
{
    internal static ProfileMetric Bmr(EnergyEstimate estimate) => new(
        "Estimated BMR", $"{estimate.Resting:N0} kcal/day", "Basal metabolic rate (BMR)",
        "BMR is the energy your body uses at complete rest for basic functions like breathing and keeping your heart beating.\n\n" +
        $"CalorieContext estimates your resting energy at {estimate.Resting:N0} kcal/day using your age, sex, height and current weight. " +
        "This estimate excludes activity. Maintenance includes your usual activity.");

    internal static ProfileMetric Maintenance(EnergyEstimate estimate) => new(
        "Maintenance", $"{estimate.Maintenance:N0} kcal/day", "Maintenance calories",
        "Maintenance is the average daily energy intake that would keep your weight roughly steady over time.\n\n" +
        $"We multiply your estimated resting energy by {estimate.Factor:0.###} for your usual activity, including exercise. " +
        $"That gives about {estimate.Maintenance:N0} kcal/day before any adjustment for your weight goal.");

    internal static ProfileMetric Bmi(BodyProfileStatus body)
    {
        var bmi = body.Bmi;
        var detail = bmi is double value
            ? $"Your BMI is {value:0.0}. It updates when your height or latest weight changes."
            : (body.Settings.HeightCm, body.Current) switch
            {
                (null, null) => "Add your height and current weight to see your BMI.",
                (null, _) => "Add your height to see your BMI.",
                (_, null) => "Add your current weight to see your BMI.",
                _ => "Check your height and weight to see your BMI."
            };
        return new("BMI", bmi?.ToString("0.0") ?? "—", "Body mass index (BMI)",
            "BMI compares your weight with your height. We divide weight in kilograms by height in meters squared.\n\n" +
            detail + "\n\nBMI is a screening measure. It cannot distinguish muscle from fat or diagnose a health condition.");
    }
}
