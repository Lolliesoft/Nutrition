namespace CalorieContext.Mobile;

internal static class DashboardDate
{
    internal static string Caption(DateOnly day, DateOnly today, IFormatProvider culture, Func<string, bool> fits)
    {
        var month = day.ToString("MMM d", culture);
        if (day == today)
        {
            var full = "Today · " + day.ToString("ddd, MMM d", culture);
            if (fits(full)) return full;
            return fits("Today · " + month) ? "Today · " + month : month;
        }
        var normal = day.ToString(day.Year == today.Year ? "ddd, MMM d" : "MMM d, yyyy", culture);
        return fits(normal) ? normal : day.Year == today.Year ? month : day.ToString("d", culture);
    }
}

internal readonly record struct DiaryStreak(int Current, int Longest)
{
    internal static DiaryStreak FromOrderedDays(IEnumerable<DateOnly> days, DateOnly today,
        Dictionary<int, DateOnly>? firstMilestones = null)
    {
        int current = 0, longest = 0, run = 0;
        int previous = -2;
        foreach (var day in days)
        {
            int number = day.DayNumber;
            if (number > today.DayNumber)
                break;
            if (number == previous)
                continue;
            run = number == previous + 1 ? run + 1 : 1;
            if (firstMilestones != null && run > longest && StreakBadge.For(run) != null)
                firstMilestones.TryAdd(run, day);
            longest = Math.Max(longest, run);
            if (number >= today.DayNumber - 1)
                current = run;
            previous = number;
        }
        return new DiaryStreak(current, longest);
    }

    internal static string Format(int days) => $"{days:N0} {(days == 1 ? "day" : "days")}";
}

internal sealed record DailyOverview(DiaryDaySummary Food, WaterDay Water, DiaryStreak? Streak, FastingPlan? Fasting,
    string? Note, IReadOnlyList<MedicationLog> Medications)
{
    internal DiaryDaySummary? Projection { get; init; }
    internal DailyActivity? Activity { get; init; }
    internal ScanReminder[] ScanReminders { get; init; } = [];
    internal bool CanProject => Projection != null;
    internal string? PlannedEnergy { get; init; }
    internal MealLogUndo? Undo { get; init; }
    internal ReviewPeriod? CustomWeek { get; init; }
    internal bool CustomDay { get; init; }
    internal TargetNotice? TargetUpdate { get; init; }
    internal string? FirstName { get; init; }
    internal string? GreetingAt(TimeOnly localTime)
    {
        if (string.IsNullOrWhiteSpace(FirstName)) return null;
        var period = localTime.Hour switch { >= 5 and < 12 => "morning", >= 12 and < 18 => "afternoon", _ => "evening" };
        return $"Good {period}, {FirstName}";
    }
    internal DashboardSettings Dashboard { get; init; } = new();
    internal DiaryMeal? NextMeal => Dashboard.NextMealCard ? Food.Meals.FirstOrDefault(m => m.Draft.Count != 0) : null;
    internal WeeklyBalance? WeeklyBudget { get; init; }
    internal PlanReview? ConsumedReview { get; init; }
    internal PlanReview? ProjectedReview { get; init; }
    internal IReadOnlySet<string> YesterdayMeals { get; init; } = new HashSet<string>();
}

internal sealed record HealthOverview(int FoodCount, HealthAdvisorSettings Advisor, IReadOnlyList<HealthHistoryDay> History,
    IReadOnlyList<(NutrientGoal Goal, LoggedNutrient Logged)> Nutrients)
{
    internal OverviewSettings Layout { get; init; } = new();
    internal PlanReview Checks { get; init; } = new([], []);
    internal string[] Appointments { get; init; } = [];
    internal int MedicationLogs { get; init; }
    internal double ActiveMinutes { get; init; }
    internal BiometricHistory? Biometrics { get; init; }
    internal IReadOnlyList<DiaryEntry> Entries { get; init; } = [];
}

internal sealed record HealthHistoryDay(DateOnly Day, int FoodCount, WeightCheckIn? Weight, double ActivityMinutes)
{
    internal bool HasRecords => FoodCount > 0 || Weight is not null || ActivityMinutes > 0;

    public string Date => Day.ToString("ddd, MMM d");
    public string OpenDescription => $"Open diary for {Day:D}";
    public string Summary
    {
        get
        {
            var records = new List<string>(3);
            if (FoodCount > 0)
                records.Add($"{FoodCount:N0} {(FoodCount == 1 ? "food" : "foods")}");
            if (Weight is { } weight)
                records.Add($"Weight {weight.Format(weight.Unit)}");
            if (ActivityMinutes > 0)
                records.Add($"{ActivityCheckIn.FormatMinutes(ActivityMinutes)} activity");
            return string.Join(" · ", records);
        }
    }
}
