using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobilePersonalDiaryChecks
{
    private static readonly DateOnly Today = new(2026, 12, 18);
    private static readonly FoodFavorite Key = FoodFavorite.ForCatalog(42);
    private static readonly DiaryEntry Egg = new(0, Today, "Breakfast", "Egg", 100, 42,
        new Nutrition(150, 12, 1, 10) { Details = default(NutritionDetails) with { Sodium = 100 } });

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-personal-");
        try
        {
            var store = new DiaryStore(Path.Combine(folder.FullName, "diary.sqlite"));
            Portions(store);
            Logging(store);
            Reports(store);
            Connected().GetAwaiter().GetResult();
            Transfer(store, folder.FullName);
            Console.WriteLine("Personal diary passed for servings, favorites, quick logs, history, comparison coverage, Advisor, connected dates, backup and verified delivery.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void Portions(DiaryStore store)
    {
        var serving = new PersonalPortion("My two eggs", null, 110, PortionUnit.Grams);
        var basis = ScanPortion.Ingredient(Egg);
        var recent = Egg with { Grams = 50 };
        Require(FoodPreferences.Preferred(basis, serving, recent).Nutrition.Calories == 165 &&
            FoodPreferences.Preferred(basis, null, recent).Nutrition.Calories == 75 &&
            FoodPreferences.Preferred(basis, null, recent with { FoodId = 11 }).Nutrition.Calories == 150,
            "Personal and remembered portions must stay with their original food.");
        var milk = new RecipeIngredient("Milk", 1, "cup", null, new(100, 8, 12, 2)
        {
            Details = default(NutritionDetails) with { ServingMeasurements = new(250, 2) }
        });
        var half = new PersonalPortion("Half cup", "cup", 125, PortionUnit.Grams);
        Require(half.Apply(milk)?.Nutrition.Calories == 50 && half.Apply(milk with { Serving = "glass" }) == null &&
            (half with { Amount = 0 }).Apply(milk) == null, "Changed labels and zero portions must not be applied.");
        store.SetFoodFavorite(Key, true);
        store.ChangeFoodPreference(Key, p => p.Toggle("Mornings") with { Pinned = true, Portion = serving });
        var prefs = store.ChangeFoodPreference(Key, p => p.Toggle("Lunches").Toggle("LUNCHES"));
        Require(prefs.Groups([Key]).SequenceEqual(["Mornings"]) && prefs.For(Key).Pinned &&
            !prefs.For(FoodFavorite.ForCatalog(43)).Pinned, "Pinned and collection membership is per food.");
        Reject<InvalidDataException>(() => store.ChangeFoodPreference(Key, p => p.Toggle(" ")));
        Require(store.ReadFoodPreferences().For(Key).Portion == serving, "Invalid changes must leave preferences intact.");
        store.SaveDashboardSettings(new() { CompactSummary = true, DailyNutritionButton = true, HideGreeting = true, HideActivity = true });
    }

    private static void Logging(DiaryStore store)
    {
        var first = store.ReviewScans([Egg], EntryDestination.Diary);
        store.SetProblemFood(new(ProblemFood.KeyFor(Key), Egg.Name), true);
        Require(store.LogReviewedFoods(first) == null && store.ReadDay(Today).Count == 0, "Stale Advisor review must not log.");
        var marked = store.ReviewScans([Egg], EntryDestination.Diary);
        Require(marked.Checks.Alerts.Any(x => x.Contains("problem food")), "Quick log needs problem food alerts.");
        var one = store.LogReviewedFoods(marked)!;
        Require(one.Added.Single().Id > 0 && store.LogReviewedFoods(marked) == null, "A double tap must not repeat a review.");
        var manual = Egg with { Name = "Manual", FoodId = null, Grams = null, Nutrition = new(12, null, null, 0) };
        store.Save(manual);
        var source = store.ReadDay(Today).ToArray();
        Require(store.PastMeals(Today, "Breakfast", 0).Single().Count == 2 && store.PastMeals(Today, "Lunch", 0).Length == 0 &&
            store.PastMeals(Today.AddDays(-1), null, 0).Length == 0, "History respects date and meal.");
        var yesterday = Today.AddDays(-1);
        var copies = source.Select(e => DiaryStore.RepeatFood(e, yesterday, "Lunch")).ToArray();
        var review = store.ReviewScans(copies, EntryDestination.Diary);
        var copied = store.LogReviewedFoods(review, source)!;
        Require(copied.Added.Length == 2 && copied.Added.All(e => e.Meal == "Lunch") && store.UndoQuickLog(copied)
            && !store.UndoQuickLog(copied) && store.ReadDay(yesterday).Count == 0, "Undo removes just the copied batch once.");
        var twice = store.LogReviewedFoods(review, source)!;
        store.Save(twice.Added[0] with { Name = "Edited" });
        Require(!store.UndoQuickLog(twice) && store.ReadDay(yesterday).Count == 2, "One edit protects the whole batch.");
        var earlier = Today.AddDays(-2);
        var selected = new[] { one.Added.Single() };
        var subset = store.ReviewScans([DiaryStore.RepeatFood(selected[0], earlier, "Dinner")], EntryDestination.Diary);
        store.Save(selected[0] with { Name = "New name" });
        Require(store.LogReviewedFoods(subset, selected) == null, "A changed source must invalidate history selection.");
        var refreshed = store.ReadDay(Today).Single(e => e.FoodId == 42);
        var only = store.ReviewScans([DiaryStore.RepeatFood(refreshed, earlier, "Dinner")], EntryDestination.Diary);
        Require(store.LogReviewedFoods(only, [refreshed]) != null && store.ReadDay(earlier).Count == 1, "Select a single item.");
    }

    private static void Reports(DiaryStore store)
    {
        store.SaveHealthAdvisorSettings(new(new(true, 95), default));
        var report = store.ReadAdvisorHistory(Today, 7);
        Require(report.Days.Length == 3 && report.Days.All(d => d.Review.Alerts.Count > 0)
            && report.Highlights.Any(h => h.Contains("3 days above")), "Check each logged day against current Advisor preferences.");
        var sodium = DiaryNutrient.Optional.First();
        var trend = store.ReadComparison(Today, 7, sodium);
        Require(trend.CurrentAverage == 100 && trend.Current.Count(p => p.Value != null) == 1 &&
            trend.Current[^1].Amount == "100 mg" && trend.Current[^1].Value == null &&
            trend.Reference == 95 && trend.PriorAverage == null && trend.ChangePercent == null, "Partial totals cannot skew averages.");
        var comparison = HistoryComparison.ForNutrition(Today, 7, HistoryComparison.Metrics[0],
            [Egg, Egg with { Day = Today.AddDays(-7), Nutrition = new(100, 1, 1, 1) },
            Egg with { Day = Today.AddDays(-14) }], null);
        Require(comparison.ChangePercent == 50 && comparison.Pairs[0].Current.Day == Today &&
            comparison.Pairs[^1].Prior.Day == Today.AddDays(-13), "Periods have equal lengths and independent means.");
        Require(HistoryComparison.ForNutrition(Today, 7, sodium, [Egg, Egg with { Day = Today.AddDays(-8),
            Nutrition = default(Nutrition) with { Details = default(NutritionDetails) with { Sodium = 0 } } }], null)
            .ChangePercent == null, "No percentage change from zero.");
    }

    private static async Task Connected()
    {
        var bp = HealthMeasureInfo.All.Single(m => m.Metric == HealthMeasure.BloodPressure);
        int calls = 0;
        Task<HealthRead[]> Read(DateOnly date, HealthMeasureInfo[] types, CancellationToken token)
        {
            calls++;
            Require(types.Single() == bp && date >= Today.AddDays(-27), "Request only the selected reading in range.");
            return Task.FromResult<HealthRead[]>([date == Today.AddDays(-2) ? new(bp, HealthReadState.NoPermission)
                : new(bp, HealthReadState.Available, new(120, [new("test", "Test source")], Diastolic: 80))]);
        }
        var series = await HistoryComparison.ForConnectionAsync(Today.AddDays(-2), 14, Today, bp, WeightUnit.Kilograms, Read, default);
        Require(calls == 26 && series.Prior.Count(p => p.Value != null) == 12 &&
            series.Current[^1].Value == null && series.Current[^2].Second == 80 &&
            series.Current[^2].Detail == "Test source", "Respect source provenance, missing permissions and paired vitals.");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            await HistoryComparison.ForConnectionAsync(Today, 7, Today, bp, WeightUnit.Kilograms, Read, cancellation.Token);
            throw new Exception("Cancellation did not stop connected reads.");
        }
        catch (OperationCanceledException) { Require(calls == 26, "No provider reads after cancellation."); }
    }

    private static void Transfer(DiaryStore store, string cache)
    {
        var pending = store.LogReviewedFoods(store.ReviewScans([Egg], EntryDestination.Diary))!;
        using var bytes = new MemoryStream();
        var info = store.StageVerifiedBackup(bytes, cache, DateTimeOffset.UtcNow);
        Require(info.FoodSettings == 1 && bytes.Position == 0, "Verify before presenting the backup.");
        DiaryStore.VerifyDelivery(bytes, new MemoryStream(bytes.ToArray()));
        Reject<IOException>(() => DiaryStore.VerifyDelivery(bytes, new MemoryStream(bytes.ToArray()[..^1])));
        var changed = bytes.ToArray();
        changed[^1] ^= 1;
        Reject<IOException>(() => DiaryStore.VerifyDelivery(bytes, new MemoryStream(changed)));
        using var backup = DiaryStore.PrepareAndroidBackup(bytes, cache);
        store.ChangeFoodPreference(Key, _ => new());
        store.RestoreAndroidBackup(backup, cache, s => s.CopyTo(Stream.Null));
        var choice = store.ReadFoodPreferences().For(Key);
        var cards = store.ReadDashboardSettings();
        Require(choice.Portion?.Amount == 110 && choice.Pinned && choice.Collections.SequenceEqual(["Mornings"]) &&
            cards.HideGreeting && cards.HideActivity && cards.DailyNutritionButton && cards.CompactSummary, "Restore personalized settings.");
        Require(!store.UndoQuickLog(pending), "A restore invalidates the prior Undo receipt.");
        File.AppendAllText(backup.DatabasePath, "altered");
        Reject<InvalidDataException>(() => store.RestoreAndroidBackup(backup, cache, _ => throw new Exception("Stale backup was accepted.")));
    }

    private static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
