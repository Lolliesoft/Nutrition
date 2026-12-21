using System.Diagnostics;
using System.Globalization;
using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static partial class MobileMealPlanChecks
{
    private static void CheckStability310(string folder, DateOnly day)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        Require(DashboardDate.Caption(day, day, culture, _ => true).StartsWith("Today · Tue", StringComparison.Ordinal)
            && DashboardDate.Caption(day, day, culture, t => t.Length <= 14) == "Today · Dec 15"
            && DashboardDate.Caption(day, day, culture, _ => false) == "Dec 15"
            && DashboardDate.Caption(day.AddYears(-1), day, culture, _ => false).Contains("2025"),
            "Dashboard preserves date and year when the title needs to contract.");
        var compact = new WidgetInstance(12, HomeWidgetKind.Compact, 145, 125);
        var quick = new WidgetInstance(14, HomeWidgetKind.Quick, 218, 68);
        Require(compact.FitsRefresh(false, 1) && !compact.FitsRefresh(true, 1)
            && !compact.FitsRefresh(false, 1.6f) && !quick.IconsOnly(4, 1)
            && quick.IconsOnly(5, 1) && quick.IconsOnly(4, 1.5f),
            "Widget refresh, undo and scaled text share the width budget.");

        var path = Path.Combine(folder, "stability310.sqlite");
        var diary = new DiaryStore(path);
        var week = MealPlanWeek.Containing(day);
        _ = diary.ReadDailyOverview(day, day);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            db.Open();
            using var seed = db.CreateCommand();
            seed.CommandText = """
                WITH RECURSIVE dates(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM dates WHERE i < 3649),
                    meals(name) AS (VALUES('Breakfast'),('Lunch'),('Dinner'),('Snacks'))
                INSERT INTO entries (day, meal, name, grams, calories, protein, carbs, fat)
                SELECT date($day,'-' || i || ' days'), meals.name, 'Example', 100, 115, 4, 18, 3
                FROM dates CROSS JOIN meals;
                WITH RECURSIVE seq(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM seq WHERE i < 405)
                INSERT INTO recipes(id,name,servings,cooked_grams)
                SELECT printf('%032x',i), 'Soup ' || i, 2, 200 FROM seq;
                INSERT INTO recipe_ingredients(recipe_id, position, name, amount, calories, protein, carbs, fat)
                SELECT id, 0, 'Peas', 100, 115, 4, 18, 3 FROM recipes;
                """;
            seed.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            seed.ExecuteNonQuery();
        }

        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 10; i++)
        {
            var overview = diary.ReadDailyOverview(day.AddDays(-i * 365), day);
            Require(overview.Food.Meals.Sum(m => m.Count) == 4 && overview.Streak?.Current == 3650, "Long history with four foods per day.");
        }
        long overviewTime = clock.ElapsedMilliseconds;
        var recipes = diary.ReadRecipes();
        Require(recipes.Count == 405, "Large library loaded.");
        var drafts = recipes.Select(r => r.ForDiary(day, "Lunch", r.BatchNutrition, 1, PortionUnit.Servings)).ToArray();
        diary.AppendMealDrafts(drafts.Take(1).ToArray());
        clock.Restart();
        var single = diary.ReadShoppingList(week, refresh: true).Items.Single();
        long groceryTime = clock.ElapsedMilliseconds;
        Require(single.Name == "Peas" && single.Amount == 50, "Load only the recipe in the plan.");
        diary.AppendMealDrafts(drafts.Skip(1).ToArray());
        var grocery = diary.ReadShoppingList(week, refresh: true).Items.Single();
        Require(grocery.Amount == 405 * 50 && grocery.Name == single.Name, "Resolve recipe IDs across SQLite query batches.");
        var have = grocery with { State = ShoppingState.Have };
        Require(diary.TrySaveShoppingItem(week, 0, grocery, have)
            && diary.TryToggleShoppingItem(week, 0, have)
            && diary.TrySaveShoppingItem(week, 0, have.Toggled, have)
            && diary.ReadShoppingList(week).Items.Single() == have, "Undo from Have restores the original item.");
        Require(diary.TryToggleShoppingItem(week, 0, have) && diary.TryToggleShoppingItem(week, 0, have.Toggled)
            && !diary.TrySaveShoppingItem(week, 0, have.Toggled, have), "Undo cannot overwrite a later purchase.");

        using var archive = new MemoryStream();
        clock.Restart();
        var summary = diary.StageVerifiedBackup(archive, folder, DateTimeOffset.UtcNow);
        Require(summary.Entries == 14600 && summary.Recipes == 405 && summary.FirstDay == day.AddDays(-3649)
            && summary.LastDay == day, "Verified backup counts match the source diary.");
        var restored = new DiaryStore(Path.Combine(folder, "restored310.sqlite"));
        using (var backup = DiaryStore.PrepareAndroidBackup(archive, folder))
            restored.RestoreAndroidBackup(backup, folder, null);
        var duration = clock.ElapsedMilliseconds;
        Require(restored.ReadDailyOverview(day, day).Streak?.Current == 3650 && restored.ReadRecipes().Count == 405
            && restored.ReadShoppingList(week).Items.Single().IsChecked, "Long diary and shopping status restored.");
        using var truncated = new MemoryStream(archive.ToArray(), 0, (int)archive.Length / 2);
        RequireThrows<IOException>(() => DiaryStore.VerifyDelivery(archive, truncated), "Truncated delivery must fail verification.");
        truncated.Position = 0;
        RequireThrows<InvalidDataException>(() =>
        {
            using var rejected = DiaryStore.PrepareAndroidBackup(truncated, folder);
        }, "Do not accept a truncated backup.");
        Require(restored.ReadDailyOverview(day, day).Food.Meals.Sum(m => m.Count) == 4, "Failed backup left existing entries intact.");
        Console.WriteLine($"Android 0.7.310 · 14,600 entries, 405 recipes · 10 dashboard reads {overviewTime} ms, one-recipe list {groceryTime} ms, verified backup and restore {duration} ms.");
    }
}
