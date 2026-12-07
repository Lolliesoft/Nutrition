using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileMealPlanChecks
{
    internal static async Task RunAsync()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-plans-");
        try
        {
            await CheckPlanAsync(Path.Combine(folder.FullName, "diary.sqlite"));
            Console.WriteLine("Android meal planner passed for migration, draft dates, projections, atomic logging, and concurrent retries.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static async Task CheckPlanAsync(string path)
    {
        var day = new DateOnly(2026, 12, 31);
        var otherDay = day.AddDays(1);
        var targets = new DiaryTargets(2000, 120, 245, 60);
        var advisor = new HealthAdvisorSettings(new(true, 1800), default, new(true, 45));
        var existing = new DiaryEntry(0, day, "After workout", "Already logged", null, null, new Nutrition(400, 20, 34, 1));
        var product = new SavedProduct("036000291452", "Test snack", "packet", new Nutrition(80, null, 10, 0)
        {
            Details = default(NutritionDetails) with { Sodium = 50 }
        });
        var seeded = new DiaryStore(path);
        seeded.Save(existing);
        var originalServing = product.ForDiary(day.AddDays(-1), "Lunch", 1.5);
        seeded.Save(originalServing);
        seeded.SaveMeal(day.AddDays(-1), "Lunch", "Test lunch");
        seeded.SaveTargetEdits(default, targets);
        seeded.SaveHealthAdvisorSettings(advisor);
        seeded.SaveProduct(product, editing: false);
        RunSql(path, MobileIterationChecks.RemoveIterationTables + """
            DROP TABLE open_food_facts_products;
            DROP TABLE water_entries;
            DROP TABLE activity_checkins;
            DROP TABLE weight_checkins;
            DROP TABLE planned_entries;
            PRAGMA user_version = 4;
            """);

        var diary = new DiaryStore(path);
        var plan = diary.ReadMealPlan(day);
        var logged = plan.Logged.Single();
        Require(plan.Draft.Count == 0 && logged == existing with { Id = logged.Id }
            && plan.Targets == targets && diary.ReadHealthAdvisorSettings() == advisor
            && diary.ReadSavedProduct(product.Barcode)?.Name == product.Name,
            "Updating a v4 diary preserves existing entries, targets, checks, and barcode labels.");

        var oatmeal = new DiaryEntry(0, day, "Breakfast", "Draft oats", 75, 1234, new Nutrition(150, 0, null, 2));
        diary.Save(oatmeal, EntryDestination.Draft);
        diary.Save(oatmeal with { Day = otherDay, Name = "Other day" }, EntryDestination.Draft);
        var reopened = new DiaryStore(path);
        plan = reopened.ReadMealPlan(day);
        var draftOats = plan.Draft.Single();
        Require(draftOats == oatmeal with { Id = draftOats.Id }
            && reopened.ReadDraftDays(day).SetEquals([day])
            && reopened.ReadDraftDays(otherDay).SetEquals([otherDay])
            && reopened.ReadLoggedDays(otherDay).Count == 0
            && reopened.ReadWeek(day).Days[^1].Calories.Subtotal == 400,
            "Drafts persist by date without marking a diary day or changing weekly trends.");
        var projection = DiaryDaySummary.Create(plan.ProjectedEntries(), plan.Targets);
        Require(projection.Calories.Logged.Subtotal == 550 && projection.Calories.Remaining == 1450
            && projection.Carbs.Logged is { Subtotal: 34, KnownEntries: 1, EntryCount: 2 }
            && projection.Carbs.Remaining is null && projection.Protein.Logged is { Subtotal: 20, IsComplete: true },
            "Projected totals combine logged and draft food, count zero, and keep missing values visible.");
        Require(draftOats.Id == logged.Id
            && reopened.ReadEntryContext(day, EntryDestination.Draft, draftOats.Id).SequenceEqual([logged]),
            "Editing a draft excludes only that draft row when a diary ID matches.");

        var saved = reopened.ReadSavedMeals().Single();
        reopened.AddSavedMeal(saved.Id, day, logged.Meal, EntryDestination.Draft);
        var savedPortion = reopened.ReadMealPlan(day).Draft.Last();
        Require(savedPortion.Meal == logged.Meal && savedPortion.Serving == "packet" && savedPortion.Quantity == 1.5
            && savedPortion.Nutrition == originalServing.Nutrition,
            "Adding a saved meal preserves its serving amounts, nutrition, and selected destination.");
        reopened.Save(oatmeal with { Name = "Remove this food" }, EntryDestination.Draft);
        reopened.Delete(reopened.ReadMealPlan(day).Draft.Last(), EntryDestination.Draft);
        Require(reopened.ReadMealPlan(day).Draft.Count == 2 && reopened.ReadDay(day).SequenceEqual([logged]),
            "Removing a draft food leaves both the other draft foods and the diary intact.");

        var beforeEdit = reopened.ReadMealPlan(day).Draft;
        var edited = draftOats with { Grams = 150, Meal = "Dinner", Nutrition = draftOats.Nutrition.Scale(2) };
        reopened.Save(edited, EntryDestination.Draft);
        RequireThrows<InvalidOperationException>(() => reopened.AddPlanToDiary(day, beforeEdit),
            "Logging asks for another review when the draft changed after preview.");
        var reviewed = reopened.ReadMealPlan(day).Draft;
        Require(reviewed.First() == edited, "Edited draft food saves its meal, portion, and nutrition.");

        RunSql(path, """
            CREATE TRIGGER block_plan_removal BEFORE DELETE ON planned_entries BEGIN
                SELECT RAISE(ABORT, 'Test storage failure');
            END;
            """);
        RequireThrows<SqliteException>(() => reopened.AddPlanToDiary(day, reviewed),
            "A failure while clearing the plan rolls back the diary inserts.");
        Require(reopened.ReadDay(day).SequenceEqual([logged]) && reopened.ReadMealPlan(day).Draft.SequenceEqual(reviewed),
            "A failed transfer keeps both the original diary and the draft.");
        RunSql(path, "DROP TRIGGER block_plan_removal;");

        var added = await Task.WhenAll(Task.Run(() => diary.AddPlanToDiary(day, reviewed)),
            Task.Run(() => reopened.AddPlanToDiary(day, reviewed)));
        var result = reopened.ReadMealPlan(day);
        Require(added.Order().SequenceEqual([0, 2]) && result.Draft.Count == 0
            && result.Logged.Count == 3 && result.Logged.First() == logged
            && result.Logged.Skip(1).Zip(reviewed).All(pair => pair.First == pair.Second with { Id = pair.First.Id })
            && reopened.ReadDraftDays(day).Count == 0 && reopened.ReadMealPlan(otherDay).Draft.Count == 1
            && reopened.ReadWeek(day).Days[^1].Calories.Subtotal == 820,
            "Concurrent adds move each food once, consume only the reviewed draft, and update weekly totals.");
    }

    private static void RunSql(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void RequireThrows<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
