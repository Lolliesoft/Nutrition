using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record WeeklyNutrientRow(string Name, string Value, int CompleteDays, int LoggedDays)
{
    public string Coverage => $"{CompleteDays:N0} of {LoggedDays:N0}";
}

internal sealed record WeeklyChange(string Name, string Unit, TrendAverage Current, TrendAverage Previous)
{
    internal double? Difference => Current.Amount - Previous.Amount;
    public string PreviousValue => Previous.Amount is double value ? DiaryTargets.Format(value, Unit) : "—";
    public string Change => Difference is not double delta ? "—"
        : Math.Abs(delta) < 0.0000001 ? "No change"
        : (delta < 0 ? "−" : "+") + DiaryTargets.Format(Math.Abs(delta), Unit);
    public string Coverage => $"{Previous.Days} → {Current.Days}";
}

internal sealed record HealthComparisonRow(string Name, string Previous, string Current, string Coverage)
{
    // One snapshot per date, context and unit. A busy day must not outweigh other days.
    internal static HealthComparisonRow[] Create(DateOnly end, BiometricHistory history, IReadOnlyList<ActivityDayTotal> workouts)
    {
        var first = DiaryWeek.FirstDay(end);
        var result = new List<HealthComparisonRow>();
        foreach (var group in history.Readings.Where(r => r.Metric != BioMetric.Weight)
            .GroupBy(r => (r.Metric, r.Unit, r.Context))
            .OrderBy(g => g.Key.Metric).ThenBy(g => g.Key.Unit).ThenBy(g => g.Key.Context))
        {
            var (metric, unit, context) = group.Key;
            var latest = group.GroupBy(r => r.Day).Select(day => day.OrderBy(r => r.Minute).ThenBy(r => r.Id).Last());
            string name = Measurement.For(metric).Name + (context.Length == 0 ? "" : $" · {context}");
            Add(name, unit, latest.Select(r => (r.Day, r.Value, r.Diastolic)));
        }
        Add("Recorded activity", "min", workouts.Select(d => (d.Day, d.Minutes, (double?)null)));
        return result.ToArray();

        void Add(string name, string unit, IEnumerable<(DateOnly Day, double Value, double? Lower)> values)
        {
            var rows = values.Where(v => v.Day <= end && end.DayNumber - v.Day.DayNumber < 14).ToArray();
            var before = rows.Where(r => r.Day < first && first.DayNumber >= 7).ToArray();
            var after = rows.Where(r => r.Day >= first).ToArray();
            if (before.Length + after.Length == 0) return;
            string Mean((DateOnly Day, double Value, double? Lower)[] days)
            {
                if (days.Length == 0) return "—";
                var pair = days.Average(r => r.Lower) is double lower ? $"/{lower:0.#}" : "";
                return $"{days.Average(r => r.Value):0.##}{pair} {unit}";
            }
            result.Add(new(name, Mean(before), Mean(after), $"{before.Length} → {after.Length}"));
        }
    }
}

internal sealed record WeeklyReport(DateOnly End, int LoggedDays, IReadOnlyList<WeeklyNutrientRow> Nutrients,
    IReadOnlyList<DatedSummaryRow> Water, long WaterMillilitres, IReadOnlyList<DatedSummaryRow> Weights,
    string? WeightTarget, string? WeightGoalProgress)
{
    internal WeeklyRecap? Recap { get; init; }
    internal required RecapData Summary { get; init; }
    internal WorkoutPerformance? Workouts { get; init; }
    internal WorkoutEnergy? Energy { get; init; }
    internal string DateRange => DiaryWeek.FormatRange(End);
    internal HealthComparisonRow[] Health { get; init; } = [];
    internal const string HealthDescription = "Daily averages for logged days. Each measurement uses the last reading per day, unit and context. Days show previous → selected week.";
    internal WaterUnit Unit { get; init; }
    internal string? TargetSummary { get; init; }
    internal IReadOnlyList<WeeklyChange> Changes { get; init; } = [];
    internal string ComparisonSummary => DiaryWeek.FirstDay(End).DayNumber < DiaryWeek.DaysInWeek
        ? "No earlier week available."
        : $"Compared with {DiaryWeek.FormatRange(End.AddDays(-DiaryWeek.DaysInWeek))}. "
          + "Days show complete totals for the previous → selected week. A dash means there isn’t enough data.";
    internal string FoodSummary => $"{LoggedDays} of {DiaryWeek.DaysInWeek} days with food logged";
    internal string WaterSummary => Water.Count == 0 ? "No water logged this week."
        : $"{Unit.Format(WaterMillilitres)} logged across {Water.Count} {(Water.Count == 1 ? "day" : "days")}";
    internal string WeightSummary => Weights.Count == 0 ? "No weight check-ins this week."
        : $"{Weights.Count} weight {(Weights.Count == 1 ? "check-in" : "check-ins")}";
    internal const string CoverageDescription = "Complete days are counted out of the days with food logged.";

    internal static WeeklyReport Create(DiaryWeek week, IReadOnlyList<DiaryEntry> entries,
        IReadOnlyList<DiaryNutrient> selected, BodyProfile profile)
    {
        var rows = new List<WeeklyNutrientRow>(4 + selected.Count);
        var changes = new List<WeeklyChange>(4 + selected.Count);
        var byDay = entries.ToLookup(entry => entry.Day);
        var first = week.Days[0].Date;
        var previous = first.DayNumber < DiaryWeek.DaysInWeek ? [] :
            Enumerable.Range(0, DiaryWeek.DaysInWeek).Select(i => byDay[first.AddDays(i - DiaryWeek.DaysInWeek)]).ToArray();
        Add("Calories", "kcal", week.Calories, n => n.Calories, Nutrition.FormatCalories(week.Calories.Amount));
        Add("Protein", "g", week.Protein, n => n.Protein, Nutrition.FormatGrams(week.Protein.Amount));
        Add("Carbs", "g", week.Carbs, n => n.Carbs, Nutrition.FormatGrams(week.Carbs.Amount));
        Add("Fat", "g", week.Fat, n => n.Fat, Nutrition.FormatGrams(week.Fat.Amount));
        foreach (var nutrient in selected)
        {
            var average = TrendAverage.FromCompleteDays(week.Days.Select(day =>
                LoggedNutrient.ForDay(byDay[day.Date], nutrient.Read)));
            Add(nutrient.Name, nutrient.Unit, average, nutrient.Read,
                average.Amount is double amount ? DiaryTargets.Format(amount, nutrient.Unit) : "—");
        }

        var latest = week.CheckIns.Weights.LastOrDefault();
        var body = new BodyProfileStatus(profile, latest);
        string? progress = latest is not null && body.GoalFraction is double fraction
            ? $"{fraction.ToString("P0", CultureInfo.CurrentCulture)} toward goal · check-in {latest.Day:MMM d}" : null;
        return new(week.Days[^1].Date, week.LoggedDays, rows,
            week.Water.Select(day => new DatedSummaryRow(day.Day, week.Unit.Format(day.Millilitres))).ToArray(),
            week.Water.Sum(day => day.Millilitres),
            week.CheckIns.Weights.Select(weight => new DatedSummaryRow(weight.Day, weight.Format(body.Unit))).ToArray(),
            body.TargetText is string target ? $"Current target {target}" : null, progress)
        {
            Unit = week.Unit,
            Summary = new RecapData(week.Days, week.Water, week.CheckIns.ActivityDays, week.Unit),
            TargetSummary = week.CalorieTargetSummary,
            Changes = changes
        };

        void Add(string name, string unit, TrendAverage average, Func<Nutrition, double?> read, string formatted)
        {
            var prior = TrendAverage.FromCompleteDays(previous.Select(day => LoggedNutrient.ForDay(day, read)));
            changes.Add(new WeeklyChange(name, unit, average, prior));
            rows.Add(new(name, formatted, average.Days, week.LoggedDays));
        }
    }
}
