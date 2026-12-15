using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record TrendDay(DateOnly Date, LoggedNutrient Calories, LoggedNutrient Protein, LoggedNutrient Carbs,
    LoggedNutrient Fat)
{
    internal bool HasEntries => Calories.EntryCount > 0;

    internal static TrendDay Create(DateOnly date, IEnumerable<DiaryEntry> foods) => new(date,
        LoggedNutrient.ForDay(foods, static nutrition => nutrition.Calories),
        LoggedNutrient.ForDay(foods, static nutrition => nutrition.Protein),
        LoggedNutrient.ForDay(foods, static nutrition => nutrition.Carbs),
        LoggedNutrient.ForDay(foods, static nutrition => nutrition.Fat));
}

internal readonly record struct TrendAverage(double? Amount, int Days)
{
    internal static TrendAverage FromCompleteDays(IEnumerable<LoggedNutrient> days)
    {
        int count = 0;
        double average = 0;
        foreach (var day in days)
        {
            if (day is { EntryCount: > 0, IsComplete: true, Subtotal: double amount })
                average += (amount - average) / ++count;
        }
        return new TrendAverage(count == 0 ? null : average, count);
    }
}

internal sealed class DiaryWeek
{
    internal const int DaysInWeek = 7;
    internal static readonly DateOnly FirstWeekEnd = DateOnly.MinValue.AddDays(DaysInWeek - 1);

    private DiaryWeek(TrendDay[] days, double? calorieTarget, WeekCheckIns checkIns, IReadOnlyList<WaterDayTotal> water)
    {
        Days = days;
        LoggedDays = days.Count(day => day.HasEntries);
        CalorieTarget = calorieTarget;
        CheckIns = checkIns;
        Water = water;
        Calories = TrendAverage.FromCompleteDays(days.Select(day => day.Calories));
        Protein = TrendAverage.FromCompleteDays(days.Select(day => day.Protein));
        Carbs = TrendAverage.FromCompleteDays(days.Select(day => day.Carbs));
        Fat = TrendAverage.FromCompleteDays(days.Select(day => day.Fat));
    }

    internal IReadOnlyList<TrendDay> Days { get; }
    internal int LoggedDays { get; }
    internal double? CalorieTarget { get; }
    internal string? CalorieTargetSummary
    {
        get
        {
            if (CalorieTarget is not double target || Calories.Days == 0)
                return null;
            int above = Days.Count(d => d.HasEntries && d.Calories.IsComplete && d.Calories.Subtotal > target);
            return $"{Calories.Days - above} at or below · {above} above {Nutrition.FormatCalories(target)} on days with complete calorie data.";
        }
    }
    internal TrendAverage Calories { get; }
    internal TrendAverage Protein { get; }
    internal TrendAverage Carbs { get; }
    internal TrendAverage Fat { get; }
    internal WeekCheckIns CheckIns { get; }
    internal IReadOnlyList<WaterDayTotal> Water { get; }

    internal static DateOnly ClampEnd(DateOnly date) => date < FirstWeekEnd ? FirstWeekEnd : date;
    internal static DateOnly FirstDay(DateOnly end) => ClampEnd(end).AddDays(1 - DaysInWeek);
    internal static DateOnly Shift(DateOnly end, int weeks) => DateOnly.FromDayNumber((int)
        Math.Clamp(end.DayNumber + (long)weeks * DaysInWeek, FirstWeekEnd.DayNumber, DateOnly.MaxValue.DayNumber));

    internal static string FormatRange(DateOnly end)
    {
        var first = FirstDay(end);
        var culture = CultureInfo.CurrentCulture;
        return first.ToString(first.Year == end.Year ? "MMM d" : "MMM d, yyyy", culture)
            + " – " + end.ToString("MMM d, yyyy", culture);
    }

    internal static DiaryWeek Create(DateOnly end, IEnumerable<DiaryEntry> entries, DiaryTargets targets,
        WeekCheckIns? checkIns = null, IReadOnlyList<WaterDayTotal>? water = null)
    {
        var start = FirstDay(end);
        var byDay = entries.ToLookup(entry => entry.Day);
        var days = new TrendDay[DaysInWeek];
        for (int index = 0; index < days.Length; index++)
        {
            var date = start.AddDays(index);
            days[index] = TrendDay.Create(date, byDay[date]);
        }
        double? target = targets.Calories is double amount && double.IsFinite(amount) && amount > 0 ? amount : null;
        return new DiaryWeek(days, target, checkIns ?? WeekCheckIns.Empty, water ?? []);
    }
}
