namespace CalorieContext.Mobile;

internal readonly record struct DiaryStreak(int Current, int Longest)
{
    internal static DiaryStreak FromOrderedDays(IEnumerable<DateOnly> days, DateOnly today)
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
            longest = Math.Max(longest, run);
            if (number >= today.DayNumber - 1)
                current = run;
            previous = number;
        }
        return new DiaryStreak(current, longest);
    }

    internal static string Format(int days) => $"{days:N0} {(days == 1 ? "day" : "days")}";
}

internal sealed record DailyOverview(DiaryDaySummary Food, WaterDay Water, DiaryStreak? Streak, FastingPlan? Fasting);

internal sealed record HealthOverview(int FoodCount, LoggedNutrient Sodium, LoggedNutrient SaturatedFat,
    LoggedNutrient Carbohydrates, HealthAdvisorSettings Advisor, IReadOnlyList<HealthHistoryDay> History,
    IReadOnlyList<(AdvisorNutrient Nutrient, double? Maximum, LoggedNutrient Logged)> KidneyNutrients);

internal sealed record HealthHistoryDay(DateOnly Day, int FoodCount, WeightCheckIn? Weight, long ActivityMinutes)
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
