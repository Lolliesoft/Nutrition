using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileCopyDayChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-copy-day-");
        try
        {
            var diary = new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite"));
            var day = new DateOnly(2026, 12, 7);
            var previous = day.AddDays(-1);
            var alreadyLogged = new DiaryEntry(0, day, "Dinner", "Existing food", 50, 173944, new(45, 1, 12, 0));
            var source = new DiaryEntry(0, previous, "Breakfast", "Catalog food", 100, 173944, new Nutrition(89, 1, 23, 0)
            {
                Details = default(NutritionDetails) with { Potassium = 358, Sodium = 1 }
            });
            var label = new SavedProduct("036000291452", "Product", "30 g", new(120, null, 4, 3));
            var recipe = new Recipe(Guid.NewGuid().ToString("N"), "Recipe", 4, null,
                [new("Oats", 100, null, null, new Nutrition(400, 4, 52, 5))]);
            diary.Save(alreadyLogged);
            diary.Save(source);
            diary.Save(label.ForDiary(previous, "Afternoon snack", 1.5));
            diary.Save(recipe.ForDiary(previous, "Dinner", recipe.BatchNutrition, 2, RecipePortionUnit.Servings));
            diary.Save(source with { Name = "Draft source food" }, EntryDestination.Draft);
            diary.SaveWater(new WaterEntry(0, previous, 300, 480));
            diary.SaveWater(new WaterEntry(0, day, 250, 500));
            diary.SaveActivity(new ActivityCheckIn(0, previous, "Walk", 20));
            diary.SaveWeight(new WeightCheckIn(previous, 60, WeightUnit.Kilograms));

            var original = diary.ReadDay(previous);
            Require(diary.CopyDayFoods(previous, day) == 3, "Copy adds exactly the recorded foods.");
            var destination = diary.ReadDay(day);
            Require(destination.Count == 4 && destination[0].Name == "Existing food", "Copy appends to a populated diary day.");
            Require(destination.Skip(1).Zip(original).All(pair => pair.First.Id != pair.Second.Id
                && pair.First == (pair.Second with { Day = day, Id = pair.First.Id })),
                "Copy gives each new entry an ID and preserves meal, serving, full nutrition, and source.");
            Require(original.SequenceEqual(diary.ReadDay(previous)), "The source entries remain intact.");
            Require(diary.ReadDailyOverview(day, day).Water.Millilitres == 250 && diary.ReadMealPlan(day).Draft.Count == 0
                && !diary.ReadWeek(day).CheckIns.Weights.Any(weight => weight.Day == day)
                && !diary.ReadWeek(day).CheckIns.ActivityDays.Any(activity => activity.Day == day),
                "Copy is limited to logged foods.");
            Require(diary.CopyDayFoods(day.AddDays(-2), day) == 0 && diary.ReadDay(day).Count == 4,
                "An empty date adds no entries.");
            try
            {
                diary.CopyDayFoods(day, day);
                throw new InvalidOperationException("The diary allowed copying a day onto itself.");
            }
            catch (ArgumentException error) when (error.ParamName == "source") { }
            Require(diary.ReadDay(day).Count == 4, "Rejecting the same date leaves the destination count intact.");
            Console.WriteLine("Android Copy day passed for append, source and portion preservation, food-only scope, and invalid dates.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
