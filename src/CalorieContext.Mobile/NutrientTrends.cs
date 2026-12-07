namespace CalorieContext.Mobile;

internal sealed record NutrientGoal(AdvisorNutrient Nutrient, double? Reference, bool IsLimit = false)
{
    internal string? Description => Reference is double amount
        ? $"Daily {(IsLimit ? "limit" : "target")} {DiaryTargets.Format(amount, Nutrient.Unit)}" : null;

    internal static NutrientGoal[] ForAdvisor(HealthAdvisorSettings advisor) =>
    [
        new(AdvisorNutrient.Sodium, advisor.Sodium.Enabled ? advisor.Sodium.Target : null),
        new(AdvisorNutrient.SaturatedFat, advisor.SaturatedFat.Enabled ? advisor.SaturatedFat.Target : null),
        .. advisor.Kidney.Nutrients.Select(item => new NutrientGoal(item.Nutrient, item.Maximum, IsLimit: true))
    ];
}

internal enum TrendCoverage { Unlogged, Unavailable, Partial, Complete }

internal readonly record struct DailyNutrientTotal(DateOnly Date, LoggedNutrient Logged)
{
    internal TrendCoverage Coverage => Logged.EntryCount == 0 ? TrendCoverage.Unlogged
        : Logged.Subtotal is null ? TrendCoverage.Unavailable
        : Logged.IsComplete ? TrendCoverage.Complete : TrendCoverage.Partial;
}

internal sealed record NutrientTrendSeries(NutrientGoal Goal, DailyNutrientTotal[] Days)
{
    internal TrendAverage Average { get; } = TrendAverage.FromCompleteDays(Days.Select(day => day.Logged));
}

internal sealed record NutrientTrendReport(DateOnly End, IReadOnlyList<NutrientTrendSeries> Series)
{
    internal const int ShortPeriod = DiaryWeek.DaysInWeek;
    internal const int LongPeriod = 30;

    internal static DateOnly FirstDay(DateOnly end, int days) =>
        DateOnly.FromDayNumber(Math.Max(DateOnly.MinValue.DayNumber, end.DayNumber + 1 - days));

    internal IReadOnlyList<NutrientTrendSeries> ForPeriod(int days) => days >= Series[0].Days.Length ? Series
        : Series.Select(series => new NutrientTrendSeries(series.Goal, series.Days[^days..])).ToArray();

    internal static NutrientTrendReport Create(DateOnly end, HealthAdvisorSettings advisor, IEnumerable<DiaryEntry> entries)
    {
        var first = FirstDay(end, LongPeriod);
        var dates = Enumerable.Range(0, end.DayNumber - first.DayNumber + 1).Select(first.AddDays).ToArray();
        var byDay = entries.ToLookup(entry => entry.Day);
        var series = NutrientGoal.ForAdvisor(advisor).Select(goal => new NutrientTrendSeries(goal,
            dates.Select(date => new DailyNutrientTotal(date, LoggedNutrient.ForDay(byDay[date], goal.Nutrient))).ToArray()));
        return new NutrientTrendReport(end, series.ToArray());
    }
}
