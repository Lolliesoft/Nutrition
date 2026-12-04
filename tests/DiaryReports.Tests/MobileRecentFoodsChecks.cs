using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileRecentFoodsChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-recents-");
        try
        {
            CheckRecentFoods(new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite")));
            Console.WriteLine("Android Recent foods checks passed for diary ordering, saved portions, and calorie previews.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckRecentFoods(DiaryStore diary)
    {
        Require(diary.ReadRecentFoods().Count == 0, "An empty diary has no recent foods.");

        var day = new DateOnly(2026, 12, 4);
        var eggNutrition = new Nutrition(155, 12.58, 1.12, 10.61)
        {
            Details = default(NutritionDetails) with { Sodium = 124, Fiber = 0 }
        };
        var egg = new DiaryEntry(0, day, "Lunch", "Egg, hard-boiled", 100, 173424, eggNutrition);
        diary.Save(egg with { Grams = 50, Nutrition = eggNutrition.Scale(0.5) });
        diary.Save(egg);
        diary.Save(egg with { Day = day.AddDays(-5), Name = "Egg", Grams = 200, Nutrition = eggNutrition.Scale(2) });
        diary.Save(new DiaryEntry(0, day.AddDays(-2), "Dinner", "Épinards", null, null, new Nutrition(70, null, null, null)));
        diary.Save(new DiaryEntry(0, day, "Dinner", "épinards", null, null, new Nutrition(90, null, null, null)));

        var soup = new DiaryEntry(0, day.AddDays(-1), "After workout", "Soup", null, null, new Nutrition(null, 0, null, 3.5))
        {
            Serving = "1 cup",
            Quantity = 0.5
        };
        diary.Import(new WindowsBackup([new("earlier Windows soup", soup)], default), useTargets: false);

        var recent = diary.ReadRecentFoods();
        Require(recent.Select(entry => entry.Name).SequenceEqual(["épinards", "Egg, hard-boiled", "Soup"]),
            "Recent foods use the latest diary date, then entry order, and group catalog IDs and case-insensitive manual names.");
        Require(recent[1].Grams == 100 && recent[1].Meal == "Lunch" && recent[1].Nutrition == eggNutrition,
            "The recent catalog food retains its last portion, meal, and nutrition snapshot.");
        Require(recent[2] == soup with { Id = recent[2].Id },
            "The recent Windows entry retains its original serving, meal, and unknown values.");

        var resized = recent[1].Nutrition.Scale(1.5);
        Require(resized.Calories == 232.5 && resized.Details.Sodium == 186
            && resized.Details.Fiber == 0 && resized.Details.AddedSugars is null,
            "Resizing a repeat portion preserves known zero and missing amounts.");
        var entries = diary.ReadDay(day);
        var adding = new NutrientCheck(LoggedNutrient.ForDay(entries, item => item.Calories), resized.Calories, null);
        var replacing = new NutrientCheck(LoggedNutrient.ForDay(entries, item => item.Calories, recent[1].Id), resized.Calories, null);
        Require(adding.Projected == 555 && replacing.Projected == 400,
            "A repeat adds to the selected day, while editing replaces the original portion.");

        diary.Save(recent[2] with { Id = 0, Day = day });
        var partial = LoggedNutrient.ForDay(diary.ReadDay(day), item => item.Calories);
        Require(partial == new LoggedNutrient(322.5, 3, 4)
            && new NutrientCheck(partial, 0, null).Projected == 322.5
            && new NutrientCheck(partial, null, null).Projected is null,
            "A partial day keeps a known subtotal, counts a zero portion, and leaves an unknown portion unprojected.");
        Require(diary.ReadDay(soup.Day).Single() == recent[2], "Logging a repeat leaves the original imported entry intact.");

        for (int index = 0; index < 35; index++)
        {
            diary.Save(new DiaryEntry(0, day.AddDays(-7), "Breakfast", $"Manual food {index}", null, null, new Nutrition(10, null, null, null)));
        }
        var bounded = diary.ReadRecentFoods();
        Require(bounded.Count == 30 && bounded[0].Name == "Soup",
            "The list is bounded after grouping and keeps the newest distinct foods.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
