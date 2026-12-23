using System.Globalization;
using CalorieContext.Core;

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

// Match dates before averaging. A workout-only date cannot reduce the intake
// from a different day, and one day with two sessions still has one vote.
internal sealed record WorkoutDayIntake(TrendDay Day, SavedActivityDay Saved)
{
    internal double? Active => Saved.CompleteKcal;
    internal double? Food => Day.HasEntries && Day.Calories.IsComplete ? Day.Calories.Subtotal : null;
    internal double? Net => Active is double active ? EnergyBalance.Net(Food, active) : null;
    internal double? Protein => Day.HasEntries && Day.Protein.IsComplete ? Day.Protein.Subtotal : null;
    internal string FoodText => Food.HasValue ? Nutrition.FormatCalories(Food) : !Day.HasEntries ? "No food logged" : "Incomplete";
    internal string ActiveText => Active.HasValue ? Nutrition.FormatCalories(Active)
        : Saved.PossibleOverlap ? "Check overlap"
        : Saved.Energy.Known > 0 ? $"{Saved.Energy.Known} of {Saved.Energy.Sessions} sessions" : "Unavailable";
    internal string ProteinText => Protein.HasValue ? Nutrition.FormatGrams(Protein)
        : !Day.HasEntries ? "No food logged" : "Incomplete";
    internal GoalCell NetCell => new(Day.Date, Net, null, Net.HasValue
        ? $"{FoodText} food − {ActiveText} active\n{Nutrition.FormatCalories(Net)} net"
        : $"Food · {FoodText}\nActive · {ActiveText}");
}

internal sealed record WorkoutDayInsights(WorkoutDayIntake[] Days, RecapStat Net, RecapStat Protein)
{
    internal const string Title = "Food & exercise";
    internal const string Description = "Averages use days with saved workouts through today. Net is logged food minus active workout calories. Only complete values count.";

    internal static WorkoutDayInsights? Create(DiaryWeek week, WorkoutEntry[] entries, DateOnly today)
    {
        var byDate = entries.ToLookup(e => e.Activity.Day);
        var days = week.Days.Where(day => day.Date <= today && byDate.Contains(day.Date)).Select(day =>
        {
            // Use the same saved active reading as the workout card. Daily
            // Health Connect totals can overlap these sessions and stay separate.
            return new WorkoutDayIntake(day, SavedActivityDay.From(byDate[day.Date].ToArray()));
        }).ToArray();
        if (days.Length == 0) return null;

        var matched = days.Where(d => d.Net.HasValue).ToArray();
        string coverage = $"{matched.Length} of {days.Length} workout {(days.Length == 1 ? "day" : "days")}";
        string calculation = matched.Length == 0 ? "Needs food and active calories on the same day"
            : $"{Nutrition.FormatCalories(matched.Average(d => d.Food))} food − {Nutrition.FormatCalories(matched.Average(d => d.Active))} active";
        if (days.Any(d => d.Saved.PossibleOverlap))
            calculation += "\nNet excludes days with possible workout overlap. Review those check-ins.";
        const RecapSections sections = RecapSections.Nutrition | RecapSections.Workouts;
        var net = new RecapStat("Net calories", Nutrition.FormatCalories(matched.Average(d => d.Net)), coverage, calculation,
            days.Select(d => d.NetCell).ToArray(), sections);

        // Protein coverage is independent of calorie coverage.
        var cells = days.Select(d => GoalCell.Create(d.Day.Date, d.Protein, d.Day.Plan.Targets.Protein,
            n => Nutrition.FormatGrams(n), d.ProteinText)).ToArray();
        var row = new GoalRow("Protein", cells);
        var protein = new RecapStat(row.Name, Nutrition.FormatGrams(days.Average(d => d.Protein)),
            $"{cells.Count(c => c.Amount.HasValue)} of {days.Length} workout {(days.Length == 1 ? "day" : "days")}",
            row.Compared == 0 ? "" : $"Goal met on {row.Reached} of {row.Compared} with targets", cells, sections);
        return new(days, net, protein);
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
    internal WorkoutDayInsights? Insights { get; init; }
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
