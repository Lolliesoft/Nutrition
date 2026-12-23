using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileTrendChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-trends-");
        try
        {
            CheckWeek(new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite")));
            CheckNutrientTrends(new DiaryStore(Path.Combine(folder.FullName, "nutrient-diary.sqlite")));
            CheckWeeklyReport(new DiaryStore(Path.Combine(folder.FullName, "weekly-report-diary.sqlite")));
            CheckGoalProjection(Path.Combine(folder.FullName, "weekly-weight.sqlite"));
            Console.WriteLine("Android weekly trends passed for date ranges, logged zero, missing coverage, and per-nutrient averages.");
            Console.WriteLine("Android nutrient trends passed for 7- and 30-day coverage, saved targets and limits, and historical dates.");
            Console.WriteLine("Android weekly report passed for imported diary entries, nutrient coverage, water totals, and selected-week weights.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckGoalProjection(string path)
    {
        var today = new DateOnly(2026, 12, 31);
        var diary = new DiaryStore(path) { PlanDay = () => today };
        diary.SaveBodyProfile(new BodyProfile(), new BodyProfile(TargetKg: 75), new(today.AddDays(-10), 82, WeightUnit.Kilograms));
        diary.SaveWeight(new(today.AddDays(-5), 81, WeightUnit.Kilograms));
        diary.SaveWeight(new(today, 80, WeightUnit.Kilograms));
        diary.SaveWeight(new(today.AddDays(1), 74, WeightUnit.Kilograms));
        var overview = diary.ReadWeekWithBodyProfile(today);
        Require(overview.Body.Current?.Day == today && overview.Milestones?.Estimate == today.AddDays(25),
            "Future check-ins do not override the latest measured weight or its projection.");
        diary.DeleteWeight(today.AddDays(-5));
        Require(diary.ReadWeekWithBodyProfile(today).Milestones!.Steps.All(s => s.Estimate == null),
            "Deleting a check-in invalidates projections that no longer have enough data.");
    }

    private static void CheckWeek(DiaryStore diary)
    {
        var start = new DateOnly(2026, 11, 26);
        var end = start.AddDays(6);
        var targets = new DiaryTargets(2000, 120, 245, 60);
        diary.SaveTargetEdits(default, targets);
        diary.Save(Food(start.AddDays(-1), "Outside week", new(900, 100, 100, 100)));
        diary.Save(Food(start, "Complete day", new(240, 20, 30, 8)));
        diary.Save(Food(start.AddDays(2), "Reported zero", new(0, 0, 0, 0)));
        diary.Import(new WindowsBackup([
            new BackupEntry("partial-known", Food(start.AddDays(3), "Known portion", new(100, 8, 12, null))),
            new BackupEntry("partial-unknown", Food(start.AddDays(3), "Incomplete portion", new(null, 4, null, 3))),
            new BackupEntry("unknown-calories", Food(start.AddDays(4), "Calories unknown", new(null, null, 42, 4)))
        ], default), useTargets: false);
        diary.Save(Food(end, "Last day", new(360, 18, 48, 12)));
        diary.Save(Food(end.AddDays(1), "Following week", new(500, 20, 100, 15)));

        var week = diary.ReadWeek(end);
        Require(week.Days.Select(day => day.Date).SequenceEqual(Enumerable.Range(0, 7).Select(start.AddDays))
            && week.LoggedDays == 5 && week.CalorieTarget == 2000, "A week spans seven dates in order and reads the current calorie target.");
        var days = week.Days.Select(day => new DailyNutrientTotal(day.Date, day.Calories)).ToArray();
        Require(days[0].Coverage == TrendCoverage.Complete && days[0].Logged.Subtotal == 240
            && days[1].Coverage == TrendCoverage.Unlogged
            && days[2].Coverage == TrendCoverage.Complete && days[2].Logged.Subtotal == 0,
            "A recorded zero is complete and an empty day has its own chart state.");
        Require(days[3].Coverage == TrendCoverage.Partial && days[3].Logged == new LoggedNutrient(100, 1, 2)
            && days[4].Coverage == TrendCoverage.Unavailable,
            "An imported day with some calorie values retains a subtotal while a fully unknown day has no numeric value.");
        Require(week.Calories == new TrendAverage(200, 3) && week.Protein == new TrendAverage(12.5, 4)
            && week.Carbs == new TrendAverage(30, 4) && week.Fat == new TrendAverage(6, 4),
            "Each nutrient averages its complete logged days, including recorded zeros and excluding partial and empty values.");

        diary.SaveTargetEdits(targets, targets with { Calories = null });
        var empty = diary.ReadWeek(end.AddDays(-30));
        Require(empty.LoggedDays == 0 && empty.Calories == new TrendAverage(null, 0) && empty.CalorieTarget is null,
            "An empty week has no average or implied calorie target.");
        Require(diary.ReadWeek(week.Days[2].Date).Days[^1].Calories.Subtotal == 0,
            "Opening Trends from an earlier diary day uses that day as the last date.");
        Require(diary.ReadWeek(DateOnly.MinValue).Days[0].Date == DateOnly.MinValue
            && diary.ReadWeek(DateOnly.MaxValue).Days[^1].Date == DateOnly.MaxValue
            && DiaryWeek.Shift(DiaryWeek.FirstWeekEnd, -1) == DiaryWeek.FirstWeekEnd
            && DiaryWeek.Shift(DateOnly.MaxValue, 1) == DateOnly.MaxValue
            && DiaryWeek.Shift(end, -1) == end.AddDays(-7), "Paging stays within the supported dates at both bounds.");
    }

    private static void CheckNutrientTrends(DiaryStore diary)
    {
        var end = new DateOnly(2026, 12, 7);
        var first = end.AddDays(-29);
        var settings = new HealthAdvisorSettings(new(true, 1500), new(false, 15), new(true, 45), new(true, 2000, null, 60));
        diary.SaveHealthAdvisorSettings(settings);
        diary.SaveTargetEdits(default, new DiaryTargets(null, 110, 175, null));

        diary.Save(Food(first.AddDays(-1), "Before report", Facts(9000, 25, 500, 200, 21)));
        diary.Save(Food(first, "First date", Facts(1000, 3, 400, 100, 12)));
        diary.Save(Food(end.AddDays(-6), "First week date", Facts(300, null, null, 30, 16)));
        diary.Save(Food(end.AddDays(-4), "Measured zeros", Facts(0, 0, 0, 0, 0)));
        diary.Save(Food(end.AddDays(-2), "Some values known", Facts(220, 1.5, 170, null, 6)));
        diary.Save(Food(end.AddDays(-2), "Different values known", Facts(null, 2.5, null, null, 3)));
        diary.Save(Food(end.AddDays(-1), "Values unavailable", Facts(null, null, null, null, null)));
        diary.Save(Food(end, "Last date", Facts(600, 10, 330, 80, 24)));
        diary.Save(Food(end, "Draft only", Facts(9000, 25, 500, 200, 21)), EntryDestination.Draft);
        diary.Save(Food(end.AddDays(1), "After report", Facts(9000, 25, 500, 200, 21)));

        var report = diary.ReadNutrientTrends(end);
        var month = report.ForPeriod(NutrientTrendReport.LongPeriod).ToDictionary(series => series.Goal.Nutrient);
        var week = report.ForPeriod(NutrientTrendReport.ShortPeriod).ToDictionary(series => series.Goal.Nutrient);
        var sodium = week[AdvisorNutrient.Sodium];
        Require(report.End == end && month.Count == 5 && month[AdvisorNutrient.Sodium].Days
                .Select(day => day.Date).SequenceEqual(Enumerable.Range(0, 30).Select(first.AddDays))
            && sodium.Days.Select(day => day.Date).SequenceEqual(Enumerable.Range(23, 7).Select(first.AddDays)),
            "Both report periods end on the selected day, span calendar boundaries, and include empty dates.");
        Require(sodium.Days[1].Coverage == TrendCoverage.Unlogged
            && sodium.Days[2] is { Coverage: TrendCoverage.Complete, Logged.Subtotal: 0 }
            && sodium.Days[4].Coverage == TrendCoverage.Partial && sodium.Days[4].Logged == new LoggedNutrient(220, 1, 2)
            && sodium.Days[5] is { Coverage: TrendCoverage.Unavailable, Logged.Subtotal: null }
            && sodium.Days[6].Logged == new LoggedNutrient(600, 1, 1),
            "Nutrient coverage preserves zero, missing fields and known subtotals while excluding draft and out-of-range foods.");
        Require(sodium.Average == new TrendAverage(300, 3) && month[AdvisorNutrient.Sodium].Average == new TrendAverage(475, 4)
            && week[AdvisorNutrient.SaturatedFat].Average is { Days: 3, Amount: double satFat } && Math.Abs(satFat - 14.0 / 3) < 0.0001
            && week[AdvisorNutrient.Phosphorus].Days[4].Coverage == TrendCoverage.Unavailable
            && week[AdvisorNutrient.Protein].Days[4].Logged == new LoggedNutrient(9, 2, 2),
            "Each nutrient uses its own complete days when calculating the period average.");

        var health = diary.ReadHealthOverview(end);
        var carbs = health.Nutrients.Single(item => item.Goal.Nutrient == AdvisorNutrient.MealCarbs);
        Require(sodium.Goal.Reference == 1500 && !sodium.Goal.IsLimit
            && week[AdvisorNutrient.SaturatedFat].Goal.Reference is null
            && week[AdvisorNutrient.Potassium].Goal is { Reference: 2000, IsLimit: true }
            && week[AdvisorNutrient.Phosphorus].Goal.Reference is null
            && week[AdvisorNutrient.Protein].Goal is { Reference: 60, IsLimit: true }
            && health.Nutrients.All(item => item.Goal.Nutrient == AdvisorNutrient.MealCarbs || item.Goal == week[item.Goal.Nutrient].Goal)
            && carbs.Goal.Reference == 175 && !carbs.Goal.IsLimit,
            "Dashboard and charts share enabled advisor references. Daily carbs use the profile's daily target.");

        diary.SaveHealthAdvisorSettings(settings with { Kidney = settings.Kidney with { Enabled = false } });
        var empty = diary.ReadNutrientTrends(DateOnly.MinValue).ForPeriod(NutrientTrendReport.ShortPeriod);
        Require(empty.Count == 2 && empty.All(series => series.Days.Length == 1 && series.Days[0].Date == DateOnly.MinValue
            && series.Average == new TrendAverage(null, 0)), "Kidney opt-out removes its series and the earliest date stays in range.");
        Require(diary.ReadNutrientTrends(DateOnly.MaxValue).Series[0].Days[^1].Date == DateOnly.MaxValue,
            "The report handles the latest supported date.");
    }

    private static void CheckWeeklyReport(DiaryStore diary)
    {
        var end = new DateOnly(2026, 12, 8);
        var first = end.AddDays(-6);
        var fibre = DiaryNutrient.Optional.Single(nutrient => nutrient.Name == "Fibre");
        var sodium = DiaryNutrient.Optional.Single(nutrient => nutrient.Name == "Sodium");
        var selenium = DiaryNutrient.Optional.Single(nutrient => nutrient.Name == "Selenium");
        diary.SaveDiaryNutrients([fibre, sodium, selenium]);

        diary.Save(Food(first, "Complete", WithDetails(new(400, 10, 50, 10), 300, 8)));
        diary.Import(new WindowsBackup([
            new BackupEntry("weekly-import", Food(first.AddDays(1), "Windows diary food", new(500, null, 60, 15)))
        ], default), useTargets: false);
        diary.Save(Food(first.AddDays(2), "Partial day", WithDetails(new(300, 20, null, 10), 100, 4)));
        diary.Save(Food(first.AddDays(2), "Missing energy and sodium", new(null, 5, 20, null)));
        diary.Save(Food(first.AddDays(3), "Reported zero", WithDetails(new(0, 0, 0, 0), 0, 0)));
        diary.Save(Food(first.AddDays(-1), "Previous week", WithDetails(new(999, 999, 999, 999), 999, 999)));
        diary.Save(Food(end.AddDays(1), "Next week", WithDetails(new(999, 999, 999, 999), 999, 999)));
        diary.Save(Food(end, "Draft only", WithDetails(new(999, 999, 999, 999), 999, 999)), EntryDestination.Draft);

        diary.SaveWater(new WaterEntry(0, first, 100, 480));
        diary.SaveWater(new WaterEntry(0, first, 650, 670));
        diary.SaveWater(new WaterEntry(0, end, 1250, 480));
        diary.SaveWater(new WaterEntry(0, end.AddDays(1), 9999, 480));
        diary.SaveWeight(new WeightCheckIn(first, 85, WeightUnit.Kilograms));
        var profile = diary.ReadBodyProfile().Settings;
        diary.SaveBodyProfile(profile, profile with { TargetKg = 75, WeightUnit = WeightUnit.Kilograms }, firstWeight: null);
        diary.SaveWeight(new WeightCheckIn(end, 80, WeightUnit.Kilograms));
        diary.SaveWeight(new WeightCheckIn(end.AddDays(1), 76, WeightUnit.Kilograms));

        var report = diary.ReadWeeklyReport(end);
        var week = diary.ReadWeek(end);
        Require(report.End == end && report.DateRange == DiaryWeek.FormatRange(end) && report.LoggedDays == week.LoggedDays
            && report.LoggedDays == 4, "The report uses the exact selected week and excludes drafts and out-of-range days.");
        Require(report.Nutrients.SequenceEqual(new WeeklyNutrientRow[]
        {
            new("Calories", Nutrition.FormatCalories(300), 3, 4),
            new("Protein", Nutrition.FormatGrams(35d / 3), 3, 4),
            new("Carbs", Nutrition.FormatGrams(110d / 3), 3, 4),
            new("Fat", Nutrition.FormatGrams(25d / 3), 3, 4),
            new("Fibre", DiaryTargets.Format(4, "g"), 2, 4),
            new("Sodium", DiaryTargets.Format(150, "mg"), 2, 4),
            new("Selenium", "—", 0, 4)
        }), "The report includes imported macro data, preserves true zero, and uses each nutrient's complete days in diary order.");
        Require(report.WaterMillilitres == 2000 && report.Water.SequenceEqual(new[] {
            new DatedSummaryRow(first, WaterEntry.Format(750)), new DatedSummaryRow(end, WaterEntry.Format(1250)) }),
            "Water counts reflect logged days with drinks combined by day.");
        Require(report.Weights.SequenceEqual(new[] { new DatedSummaryRow(first, DiaryTargets.Format(85, "kg")),
            new DatedSummaryRow(end, DiaryTargets.Format(80, "kg")) }) &&
            report.WeightTarget == $"Current target {DiaryTargets.Format(75, "kg")}" &&
            report.WeightGoalProgress == $"{0.5:P0} toward goal · check-in {end:MMM d}",
            "Goal progress uses the last check-in in the selected week and the currently saved weight goal.");

        diary.SaveDiaryNutrients([]);
        var empty = diary.ReadWeeklyReport(end.AddDays(-30));
        Require(empty.LoggedDays == 0 && empty.Nutrients.Count == 4 && empty.Nutrients.All(row => row.CompleteDays == 0 && row.Value == "—") &&
            empty.Water.Count == 0 && empty.Weights.Count == 0 && empty.WeightGoalProgress is null,
            "An empty week or a profile with no additional nutrients still opens a report without invented amounts.");

        static Nutrition WithDetails(Nutrition value, double sodiumAmount, double fibreAmount) => value with
        {
            Details = default(NutritionDetails) with { Sodium = sodiumAmount, Fiber = fibreAmount }
        };
    }

    private static Nutrition Facts(double? sodium, double? saturatedFat, double? potassium, double? phosphorus, double? protein) =>
        new Nutrition(120, protein, 12, 8)
        {
            Details = default(NutritionDetails) with
            {
                Sodium = sodium, SaturatedFat = saturatedFat, Potassium = potassium, Phosphorus = phosphorus
            }
        };

    private static DiaryEntry Food(DateOnly day, string name, Nutrition nutrition) =>
        new(0, day, "Breakfast", name, null, null, nutrition);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
