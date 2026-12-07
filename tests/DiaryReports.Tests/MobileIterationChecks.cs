using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileIterationChecks
{
    internal const string RemoveIterationTables = MobileRecipeChecks.RemoveRecipeTables + """
        DROP TABLE custom_foods;
        DROP TABLE favorite_foods;
        DROP TABLE fasting_timer;
        DROP TABLE advisor_care;
        """;

    private static readonly DateOnly Day = new(2026, 12, 6);
    private static readonly DateTimeOffset Noon = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-food-library-");
        try
        {
            string path = Path.Combine(folder.FullName, "diary.sqlite");
            var diary = new DiaryStore(path);
            var oldEntry = new DiaryEntry(0, Day, "Breakfast", "Cereal", 120, null, new(128, 3, 20, 2));
            diary.Save(oldEntry);
            using (var database = new SqliteConnection($"Data Source={path}"))
            {
                database.Open();
                using var command = database.CreateCommand();
                command.CommandText = RemoveIterationTables + "PRAGMA user_version=8;";
                command.ExecuteNonQuery();
            }

            diary = new DiaryStore(path);
            Require(diary.ReadDay(Day).Single().PortionDescription == "120 g", "The upgrade preserves an existing serving.");
            Require(diary.ReadCustomFoods().Count == 0 && diary.ReadFoodFavorites().Count == 0
                && diary.ReadFastingPlan() is null, "The upgrade starts with empty new features.");
            var favorite = CheckFoodLibrary(diary);
            var fasting = CheckFasting(diary);
            var care = CheckCare(diary);

            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder.FullName, Noon);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var reopened = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            reopened.RestoreAndroidBackup(prepared, folder.FullName, saveRecovery: null);
            Require(reopened.ReadCustomFoods().Single().Name == "Edited oats" && reopened.ReadFoodFavorites().Contains(favorite),
                "The library and favorites survive backup and restore.");
            Require(reopened.ReadFastingPlan() == fasting && reopened.ReadHealthAdvisorSettings().Care == care,
                "Fasting override and care settings survive backup and restore.");
            reopened.DeleteCustomFood(reopened.ReadCustomFoods().Single());
            Require(!reopened.ReadFoodFavorites().Contains(favorite) && reopened.ReadFavoriteState(favorite) is null
                && reopened.ReadDay(Day).Count == 2,
                "Deleting a custom food clears its favorite while keeping existing diary entries.");
            Console.WriteLine("Android serving, Custom Foods, Favorites, fasting, care checks, and v8 migration and restore passed.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static FoodFavorite CheckFoodLibrary(DiaryStore diary)
    {
        var food = new CustomFood(Guid.NewGuid().ToString("N"), "Overnight oats", "½ cup", new(150, 5, 24, null));
        var entry = food.ForDiary(Day, "Snacks", 1.5);
        diary.SaveCustomFood(food, editing: false, entry);
        var logged = diary.ReadDay(Day).Last();
        Require(logged.PortionDescription == $"{1.5:0.##} × ½ cup" && logged.Grams is null && logged.Nutrition.Calories == 225
            && logged.Nutrition.Fat is null && logged.Nutrition.Details.CustomFoodId == food.Id,
            "Custom food logging scales known values and preserves its serving and identity.");
        var favorite = FoodFavorite.ForCustom(food.Id);
        diary.SetFoodFavorite(favorite, true);
        diary.SetFoodFavorite(favorite, true);
        var catalogFavorite = FoodFavorite.ForCatalog(173944);
        diary.SetFoodFavorite(catalogFavorite, true);
        diary.SetFoodFavorite(catalogFavorite, false);
        Require(diary.ReadFoodFavorites().SetEquals([favorite]), "Favorites add, deduplicate, and remove by source identity.");

        var invalid = food with { Id = Guid.NewGuid().ToString("N"), Name = "Rolled back" };
        try
        {
            diary.SaveCustomFood(invalid, editing: false, entry with { Meal = null! });
            throw new InvalidOperationException("A diary entry missing its meal was saved.");
        }
        catch (InvalidOperationException error) when (error.Message == "Value must be set.") { }
        Require(diary.ReadCustomFoods().Count == 1, "A diary write failure also rolls back the custom food.");

        diary.SaveCustomFood(food with { Name = "Edited oats", PerServing = new(180, 5, 24, null) }, editing: true);
        Require(diary.ReadCustomFoods().Single().Name == "Edited oats" && diary.ReadDay(Day).Last() == logged,
            "Editing a library entry preserves previously recorded food and calories.");
        return favorite;
    }

    private static FastingPlan CheckFasting(DiaryStore diary)
    {
        var zone = TimeZoneInfo.Utc;
        var plan = diary.SaveFastingSchedule(new(22, 0), new(8, 0), automatic: true, Noon);
        Require(plan.Check(Noon, zone) == new FastingStatus(null, Noon.AddHours(10)), "A schedule starts at its next occurrence.");
        Require(plan.Check(Noon, zone).Describe(Noon, zone).EndsWith($"{Noon.AddHours(10):t}", StringComparison.Ordinal),
            "The schedule shows the full local start time.");
        var overnight = plan.Check(Noon.AddHours(14), zone).Active;
        Require(overnight?.Start == Noon.AddHours(10) && overnight?.End == Noon.AddHours(20),
            "The timer automatically runs through midnight, even without foreground activity.");
        var stopped = diary.SetFastingRunning(false, Noon.AddHours(14), zone)!;
        Require(stopped.Check(Noon.AddHours(15), zone) == new FastingStatus(null, Noon.AddHours(34)),
            "Stopping a scheduled fast skips its remaining window and keeps the next occurrence.");

        var manual = diary.SetFastingRunning(true, Noon.AddHours(16), zone)!;
        Require(manual.Check(Noon.AddHours(17), zone).Active is { } window && window.Start == Noon.AddHours(16),
            "A manual fast can start inside a skipped schedule.");
        var ended = diary.SetFastingRunning(false, Noon.AddHours(17), zone)!;
        Require(diary.ReadDailyOverview(Day, Day).Fasting == ended
            && ended.Check(Noon.AddHours(18), zone).Active is null, "Manual stop persists and updates today's diary.");
        Require(diary.ReadDailyOverview(Day.AddDays(-1), Day).Fasting is null, "Historic diary days leave the live timer hidden.");

        var eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var march = new DateTimeOffset(2026, 3, 8, 0, 0, 0, TimeSpan.Zero);
        var springSchedule = new FastingPlan(new(2, 30), new(9, 0), true, march);
        Require(springSchedule.Check(march.AddHours(8), eastern).Active?.Start == march.AddHours(7),
            "The spring clock change advances an invalid wall time to the first valid time.");
        return ended;
    }

    private static AdvisorCareSettings CheckCare(DiaryStore diary)
    {
        var safety = new FoodSafetyPreferences(true, true, true,
            IngredientWatch.Red40 | IngredientWatch.HighFructoseCornSyrup | IngredientWatch.Aspartame)
        {
            CaffeineSleep = true,
            PartiallyHydrogenatedOils = true
        };
        var care = new AdvisorCareSettings(CareCondition.Hyperlipidemia | CareCondition.Gout | CareCondition.Ibs |
            CareCondition.Ibd | CareCondition.Dysphagia | CareCondition.Pku, 5, 0, "Use my written plan", safety);
        var settings = new HealthAdvisorSettings(default, new(true, 12), Care: care, Labels: new(FoodAllergens.None, true));
        diary.SaveHealthAdvisorSettings(settings);
        var guided = settings with { Care = default };
        diary.SaveHealthAdvisorEdits(guided, guided with { Sodium = new(true, 1800) });
        Require(diary.ReadHealthAdvisorSettings().Care == care, "Saving guided daily checks preserves the new advisor settings.");

        var details = default(NutritionDetails) with
        {
            Ingredients = "Garlic, Red 3, Red 40, brominated vegetable oil, aspartame, partially hydrogenated soybean oil, high-fructose corn syrup",
            SaturatedFat = 5,
            AddedSugars = 3
        };
        var portion = new Nutrition(200, 4, 18, 6) { Details = details };
        var package = PackageLabelReview.Create(settings, "Test product", portion, catalogFood: false, loggedSaturatedFat: 9);
        Require(package.Checks.Any(check => check.Name == "Dysphagia" && check.Reason.Contains("Drink level 0"))
            && package.Checks.Any(check => check.Summary == "Phenylalanine source listed")
            && package.Checks.Any(check => check.Summary == "Review FODMAP ingredient")
            && package.Checks.Any(check => check.Summary.Contains("Red 3 listed"))
            && package.Checks.Any(check => check.Summary.Contains("BVO listed"))
            && package.Checks.Any(check => check.Summary.StartsWith("Partially hydrogenated"))
            && package.Checks.Any(check => check.Summary == "High-fructose corn syrup listed"),
            "Shared checks use clinician-entered levels, known nutrition and declared ingredients.");
        var unknown = PackageLabelReview.Create(settings, "Test product",
            portion with { Details = details with { AddedSugars = null } }, catalogFood: false);
        Require(unknown.Checks.Any(check => check.Summary == "Added sugars unavailable")
            && unknown.Checks.All(check => !check.Summary.StartsWith("High-fructose corn syrup")),
            "HFCS watch requires a reported added-sugars value.");

        var categoryPortion = portion with { Details = default(NutritionDetails) with { CatalogCategory = "Pork Products" } };
        Require(PackageLabelReview.Create(settings, "Pork, cured, bacon, cooked", categoryPortion, catalogFood: true)
            .Checks.Any(check => check.Summary.StartsWith("Processed meat")), "Processed meat checks use catalog category and identity.");
        Require(PackageLabelReview.Create(settings, "Alcoholic beverage, wine, table, red",
            portion with { Details = default(NutritionDetails) with { CatalogCategory = "Alcoholic Beverages" } }, catalogFood: true)
            .Checks.Any(check => check.Summary.StartsWith("Alcoholic beverage")), "Alcoholic beverage identity requires catalog evidence.");
        Require(PackageLabelReview.Create(settings, "Beverages, coffee, brewed, prepared with tap water",
            portion with { Details = default(NutritionDetails) with { CatalogDrink = "coffee" } }, catalogFood: true)
            .Checks.Any(check => check.Summary == "Caffeine source · Sleep"), "Regular brewed coffee is recognized from catalog evidence.");
        return care;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
