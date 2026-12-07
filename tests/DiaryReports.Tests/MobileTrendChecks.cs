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
            Console.WriteLine("Android weekly trends passed for date ranges, logged zero, missing coverage, and per-nutrient averages.");
            Console.WriteLine("Android nutrient trends passed for 7- and 30-day coverage, saved targets and limits, and historical dates.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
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
