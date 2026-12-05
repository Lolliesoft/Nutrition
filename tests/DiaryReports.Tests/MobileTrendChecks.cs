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
            Console.WriteLine("Android weekly trends passed for date ranges, logged zero, missing coverage, and per-nutrient averages.");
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
        var days = week.Days;
        Require(days[0].CalorieCoverage == TrendCalorieCoverage.Complete && days[0].Calories.Subtotal == 240
            && days[1].CalorieCoverage == TrendCalorieCoverage.Unlogged
            && days[2].CalorieCoverage == TrendCalorieCoverage.Complete && days[2].Calories.Subtotal == 0,
            "A recorded zero is complete and an empty day has its own chart state.");
        Require(days[3].CalorieCoverage == TrendCalorieCoverage.Partial && days[3].Calories == new LoggedNutrient(100, 1, 2)
            && days[4].CalorieCoverage == TrendCalorieCoverage.Unavailable,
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

    private static DiaryEntry Food(DateOnly day, string name, Nutrition nutrition) =>
        new(0, day, "Breakfast", name, null, null, nutrition);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
