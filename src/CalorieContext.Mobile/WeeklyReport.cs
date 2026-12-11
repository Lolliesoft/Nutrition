using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record WeeklyNutrientRow(string Name, string Value, int CompleteDays, int LoggedDays)
{
    public string Coverage => $"{CompleteDays:N0} of {LoggedDays:N0}";
}

internal sealed record WeeklyReport(DateOnly End, int LoggedDays, IReadOnlyList<WeeklyNutrientRow> Nutrients,
    IReadOnlyList<DatedSummaryRow> Water, long WaterMillilitres, IReadOnlyList<DatedSummaryRow> Weights,
    string? WeightTarget, string? WeightGoalProgress)
{
    internal string DateRange => DiaryWeek.FormatRange(End);
    internal string FoodSummary => $"{LoggedDays} of {DiaryWeek.DaysInWeek} days with food logged";
    internal string WaterSummary => Water.Count == 0 ? "No water logged this week."
        : $"{WaterEntry.Format(WaterMillilitres)} logged across {Water.Count} {(Water.Count == 1 ? "day" : "days")}";
    internal string WeightSummary => Weights.Count == 0 ? "No weight check-ins this week."
        : $"{Weights.Count} weight {(Weights.Count == 1 ? "check-in" : "check-ins")}";
    internal const string CoverageDescription = "Complete days are counted out of the days with food logged.";

    internal static WeeklyReport Create(DiaryWeek week, IReadOnlyList<DiaryEntry> entries,
        IReadOnlyList<DiaryNutrient> selected, BodyProfile profile)
    {
        var rows = new List<WeeklyNutrientRow>(4 + selected.Count)
        {
            new("Calories", Nutrition.FormatCalories(week.Calories.Amount), week.Calories.Days, week.LoggedDays),
            Macro("Protein", week.Protein),
            Macro("Carbs", week.Carbs),
            Macro("Fat", week.Fat)
        };
        var byDay = entries.ToLookup(entry => entry.Day);
        foreach (var nutrient in selected)
        {
            var average = TrendAverage.FromCompleteDays(week.Days.Select(day =>
                LoggedNutrient.ForDay(byDay[day.Date], nutrient.Read)));
            rows.Add(new(nutrient.Name, average.Amount is double amount ? DiaryTargets.Format(amount, nutrient.Unit) : "—",
                average.Days, week.LoggedDays));
        }

        var latest = week.CheckIns.Weights.LastOrDefault();
        var body = new BodyProfileStatus(profile, latest);
        string? progress = latest is not null && body.GoalFraction is double fraction
            ? $"{fraction.ToString("P0", CultureInfo.CurrentCulture)} toward goal · check-in {latest.Day:MMM d}" : null;
        return new(week.Days[^1].Date, week.LoggedDays, rows,
            week.Water.Select(day => new DatedSummaryRow(day.Day, WaterEntry.Format(day.Millilitres))).ToArray(),
            week.Water.Sum(day => day.Millilitres),
            week.CheckIns.Weights.Select(weight => new DatedSummaryRow(weight.Day, weight.Format(body.Unit))).ToArray(),
            body.TargetText is string target ? $"Current target {target}" : null, progress);

        WeeklyNutrientRow Macro(string name, TrendAverage average) =>
            new(name, Nutrition.FormatGrams(average.Amount), average.Days, week.LoggedDays);
    }
}
