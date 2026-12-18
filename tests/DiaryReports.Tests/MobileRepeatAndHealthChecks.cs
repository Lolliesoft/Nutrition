using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using HealthEventKind = NutritionDiary.Wpf.HealthEventKind;
using HealthRepeat = NutritionDiary.Wpf.HealthRepeat;

internal static class MobileRepeatAndHealthChecks
{
    private static readonly DateOnly Today = new(2026, 12, 18);
    private static readonly DateOnly Previous = Today.AddDays(-1);
    private static readonly DiaryEntry Egg = new(0, Previous, "Breakfast", "Egg", 100, 42,
        new Nutrition(150, 12, 1, 10) { Details = default(NutritionDetails) with { Sodium = 100 } });
    private static readonly DiaryEntry Toast = new(0, Previous, "Breakfast", "Toast", null, null, new(100, null, 10, 1))
        { Serving = "slice", Quantity = 1 };
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("cc-156-");
        try
        {
            DiaryStore Store(string name) => new(Path.Combine(dir.FullName, name + ".sqlite"));
            Meals(Store("meals"));
            Batches(Store("batch"));
            Layout(Store("layout"), dir.FullName);
            Diagnostics().GetAwaiter().GetResult();
            Glance(Store("glance"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }

    private static void Meals(DiaryStore store)
    {
        store.Save(Egg);
        store.Save(Toast);
        store.Save(Toast with { Day = Previous.AddDays(-89) });
        store.Save(Egg with { Grams = 80, Day = Previous.AddDays(-89) });
        store.Save(Toast with { Day = Previous.AddDays(-90) });
        store.Save(Egg with { Day = Previous.AddDays(-90) });
        store.Save(Toast with { Day = Previous.AddDays(-2), Meal = "Lunch" });
        store.Save(Egg with { Day = Previous.AddDays(-2), Meal = "Lunch" });
        var top = store.FrequentMeals(Previous, null).Single();
        Check(top.Day == Previous && top.Occurrences == 2 && store.FrequentMeals(Previous, "Lunch").Length == 0,
            "Rank matching food combinations independent of portions and order, bounded by date and meal.");
        var recipe = Toast with
        {
            Meal = "Dinner", Name = "My soup",
            Nutrition = Toast.Nutrition with { Details = Toast.Nutrition.Details with { RecipeId = Guid.NewGuid().ToString("N") } }
        };
        store.Save(recipe with { Day = Previous.AddDays(-2) });
        store.Save(recipe with { Day = Previous.AddDays(-1), Name = "Renamed soup" });
        Check(store.FrequentMeals(Previous, "Dinner").Single().Occurrences == 2,
            "Recognize earlier versions of the same saved recipe across a rename.");
        var foods = store.ReadDay(Previous).ToArray();
        var scaled = new[] { DiaryStore.RepeatFood(foods[0], Today, "Lunch", 150), DiaryStore.RepeatFood(foods[1], Today, "Lunch", .5) };
        var review = store.ReviewScans(scaled, EntryDestination.Diary);
        Check(review.Total.Calories == 275 && review.Total.Protein == null && scaled[0].Nutrition.Details.Sodium == 150 && scaled[1].Quantity == .5,
            "Recalculate from original, including missing nutrients and servings.");
        Check(store.LogReviewedFoods(store.ReviewScans([scaled[0] with { Nutrition = new(1,1,1,1) }], EntryDestination.Diary), [foods[0]]) == null,
            "Reject changes other than amount.");
        var saved = store.LogReviewedFoods(review, foods)!;
        Check(DiaryStore.HasDuplicate(scaled, store.ReadDay(Today)) && store.UndoQuickLog(saved) && store.ReadDay(Previous).SequenceEqual(foods),
            "Repetition is reversible and preserves the originals.");
        Console.WriteLine("v0.7.151 repeated meals passed for combinations, portions, validation, duplicates and undo.");
    }

    private static void Batches(DiaryStore store)
    {
        store.Save(Egg);
        store.Save(Toast);
        var old = store.ReadDiaryTransfer(Previous, Today).Entries;
        var foods = store.ReadDay(Previous).ToArray();
        var stale = store.ReviewBatch(foods, BatchAction.Copy, Today, "Lunch")!;
        store.SetProblemFood(new(ProblemFood.KeyFor(Egg)!, Egg.Name), true);
        Check(store.ApplyBatch(stale) == null, "Changed checks stop a batch.");
        var move = store.ReviewBatch(foods, BatchAction.Move, Today, "Lunch")!;
        Check(move.Checks.Alerts.Any() && !move.Duplicate, "Review new destination before moving.");
        var moved = store.ApplyBatch(move)!;
        Check(store.ReadDay(Previous).Count == 0 && store.ReadDay(Today).All(x => x.Meal == "Lunch") &&
            old.Select(x => x.Id).SequenceEqual(store.ReadDiaryTransfer(Today, Today).Entries.Select(x => x.Id)), "Moves preserve transfer IDs.");
        Check(store.UndoBatch(moved) && !store.UndoBatch(moved) && store.ReadDay(Previous).SequenceEqual(foods), "Undo moves once.");
        var removed = store.ApplyBatch(store.ReviewBatch(foods, BatchAction.Delete, Today, null)!)!;
        Check(store.ReadDay(Previous).Count == 0 && store.UndoBatch(removed) && !store.UndoBatch(removed) &&
            store.ReadDiaryTransfer(Previous, Today).Entries.SequenceEqual(old), "Delete undo restores identity and serving.");
        var repeat = store.ReviewBatch(foods, BatchAction.Copy, Previous, "Breakfast")!;
        Check(repeat.Duplicate, "Copy into same meal requires warning.");
        var copy = store.ApplyBatch(repeat)!;
        Check(store.ReadDiaryTransfer(Previous, Today).Entries.Select(x => x.Id).Distinct().Count() == 4 &&
            store.UndoBatch(copy) && !store.UndoBatch(copy), "Copies get fresh links and only copies are removed.");
        var sameDay = store.ApplyBatch(store.ReviewBatch(foods, BatchAction.Move, Previous, "Dinner")!)!;
        store.Save(store.ReadDay(Previous)[1] with { Name = "Changed" });
        Check(!store.UndoBatch(sameDay) && store.ReadDay(Previous).All(f => f.Meal == "Dinner") &&
            store.ReviewBatch(foods, BatchAction.Delete, Previous, null) == null, "No partial undo or stale deletes.");
        Console.WriteLine("v0.7.152 batch editing passed for atomic moves, copies, deletes, transfer identity and stale undo.");
    }

    private static void Layout(DiaryStore store, string cache)
    {
        var key = FoodFavorite.ForCatalog(42);
        var small = new PersonalPortion("Small", null, 40, PortionUnit.Grams);
        var large = new PersonalPortion("Large", null, 120, PortionUnit.Grams);
        store.ChangeFoodPreference(key, p => p with { Portion = small, Pinned = true });
        var pref = store.ChangeFoodPreference(key, p => p.Use(large)).For(key);
        Check(pref.Library.SequenceEqual([large, small]) && pref.UseRecent().Portion == null &&
            pref.UseRecent().Use(small).Remove(large).Library.Single() == small &&
            !(pref with { OtherPortions = [small, small with { Label = "SMALL" }] }).IsValid, "Personal serving compatibility and names.");
        var pin = new ChartPin("Calories", 365);
        var settings = store.ChangeOverview(p => p.TogglePin(pin).TogglePin(new("Sodium", 180)) with
        {
            Hidden = ["Biometrics"], Progress = p.Progress.Reverse().ToArray(), Health = p.Health.Reverse().ToArray()
        });
        Check(!settings.TogglePin(new("Not a chart", 6)).Valid && !(settings with { Health = ["Activity","Activity"] }).Valid, "Invalid layouts rejected.");
        store.Save(Egg);
        store.Save(Egg with { Day = Today.AddDays(-729), Nutrition = new(75, null, null, null) });
        store.Save(Egg with { Day = Today.AddDays(-730), Nutrition = new(35, null, null, null) });
        var (layout, charts) = store.ReadPinnedCharts(Today);
        Check(layout.Pins[0] == pin && charts[0].ChangePercent == 100 && charts[0].Pairs.Length == 365 &&
            charts[0].PriorAverage == 75 && charts[0].Peak == 150 && HistoryComparison.Bars(charts[0].Current).Length == 27,
            "Compare annual windows, excluding dates outside and retaining partial last group.");
        var dates = charts[0].Pairs[0];
        Check(dates.CurrentDate == Today.ToString("MMM d, yyyy") && dates.PriorDate == Today.AddDays(-365).ToString("MMM d, yyyy"),
            "Include the year to distinguish the same month and day in consecutive years.");
        using var bytes = new MemoryStream();
        store.StageVerifiedBackup(bytes, cache, DateTimeOffset.Now);
        using var backup = DiaryStore.PrepareAndroidBackup(bytes, cache);
        store.ChangeFoodPreference(key, _ => new());
        store.ChangeOverview(_ => new());
        var change = store.ApplyBatch(store.ReviewBatch(store.ReadDay(Previous).ToArray(), BatchAction.Delete, Previous, null)!)!;
        store.RestoreAndroidBackup(backup, cache, s => s.CopyTo(Stream.Null));
        var restored = store.ReadOverviewSettings();
        Check(!store.UndoBatch(change) && restored.Health.SequenceEqual(settings.Health) && restored.Hidden.SequenceEqual(settings.Hidden)
            && restored.Progress.SequenceEqual(settings.Progress) && restored.Pins.SequenceEqual(settings.Pins) &&
            store.ReadFoodPreferences().For(key).Library.SequenceEqual(pref.Library), "Backup restores layout and portion library.");
        Console.WriteLine("v0.7.153 serving library passed for multiple defaults, names and Android restore.");
        Console.WriteLine("v0.7.154 personalized charts passed for layout, annual history, chart grouping and restoration.");
    }

    private static async Task Diagnostics()
    {
        int calls = 0;
        var zone = TimeZoneInfo.Utc;
        var day = Today.AddDays(-8);
        var when = HealthDay.For(day, zone).Start.AddHours(13);
        bool Allowed(HealthMeasureInfo info) => info.Metric != HealthMeasure.Sleep;
        Task<HealthValue?> Read(HealthMeasure metric, HealthDay range, string? source, CancellationToken token)
        {
            calls++;
            Check(source == "watch" && range.Start >= HealthDay.For(Today.AddDays(-27), zone).Start && metric != HealthMeasure.Sleep,
                "Respect source, permission and accessible dates.");
            bool inside = when >= range.Start && when < range.End;
            return Task.FromResult<HealthValue?>(metric switch
            {
                HealthMeasure.Steps when inside => new(range.End - range.Start > TimeSpan.FromDays(1) ? 9876 : 42, [new("watch","Watch")]),
                HealthMeasure.Weight when inside => new(60000, [new("watch","Watch")], when),
                HealthMeasure.ActiveEnergy => new(0, [new("watch","Watch")]),
                HealthMeasure.Distance => new(10, [new("other","Other")]),
                HealthMeasure.HeartRate => throw new IOException(),
                _ => null
            });
        }
        var results = await HealthDiagnostics.InspectAsync(Today, zone, "watch", Allowed, Read, default);
        ConnectionReading Row(HealthMeasure type) => results.Single(r => r.Reading.Info.Metric == type);
        Check(Row(HealthMeasure.Steps).Day == day && Row(HealthMeasure.Steps).Reading.Value!.Number == 42 &&
            Row(HealthMeasure.Weight).Day == day && Row(HealthMeasure.ActiveEnergy).Day == Today &&
            Row(HealthMeasure.HeartRate).Reading.State == HealthReadState.Failed &&
            Row(HealthMeasure.Sleep).Reading.State == HealthReadState.NoPermission &&
            Row(HealthMeasure.Distance).Reading.State == HealthReadState.Failed && Row(HealthMeasure.BodyFat).Day == null &&
            calls < 40, "Distinguish daily aggregates, absent data, no access, origin mismatch and failure.");
        using var cancel = new CancellationTokenSource();
        try
        {
            await HealthDiagnostics.InspectAsync(Today, zone, null, _ => false, Read, cancel.Token, _ => cancel.Cancel());
            throw new Exception("Cancellation ignored.");
        }
        catch (OperationCanceledException) { }
        Console.WriteLine("v0.7.155 connection diagnostics passed for filtered sources, stale days, zeroes, access, failures and cancellation.");
    }

    private static void Glance(DiaryStore store)
    {
        store.Save(Egg);
        store.SetProblemFood(new(ProblemFood.KeyFor(Egg)!, Egg.Name), true);
        store.SaveActivity(new(0, Previous, "Walk", 12));
        var item = new SavedMedication(Guid.NewGuid(), "Test", "One");
        store.SaveMedication(item, false);
        store.LogMedication(Previous, item.Id, Guid.NewGuid(), null);
        var when = Previous.AddDays(-7).ToDateTime(new TimeOnly(10, 0));
        store.SaveHealthEvent(new(0, 0, "demo-weekly", "Weekly visit", HealthEventKind.Appointment, when, when.AddHours(1),
            false, TimeZoneInfo.Local.Id, "", "", new(HealthRepeat.Weekly), null, null));
        store.TrySaveBiometric(null, new(0, BioMetric.HeartRate, Previous, 600, 70, "bpm"));
        var overview = store.ReadHealthOverview(Previous);
        Check(overview.MedicationLogs == 1 && overview.ActiveMinutes == 12 && overview.Appointments.Single().Contains("Weekly visit") &&
            overview.Biometrics!.Readings.Any(r => r.Day == Previous && r.Value == 70) && overview.Checks.Alerts.Count > 0,
            "Selected day includes recurring appointments, measurements, activity, medications and alerts.");
        var next = store.ReadHealthOverview(Today);
        Check(next.MedicationLogs == 0 && next.ActiveMinutes == 0 && next.Appointments.Length == 0 && next.Checks.Alerts.Count == 0,
            "Other days do not inherit the selected day's totals.");
        Console.WriteLine("v0.7.156 Health at a glance passed for selected-day checks, repeat visits and logs.");
    }
}
