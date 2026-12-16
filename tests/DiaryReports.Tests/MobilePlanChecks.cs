using System.Globalization;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobilePlanChecks
{
    private static readonly DateOnly First = new(2026, 12, 14);
    private static readonly MacroSplit Split = new(20, 50);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-plan-history-");
        try
        {
            CheckSplit();
            CheckWater();
            CheckHistory(folder.FullName);
            CheckSources(folder.FullName);
            CheckUpgrade(folder.FullName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckSplit()
    {
        Require(Split.Calculate(1800) == new DiaryTargets(1800, 90, 225, 60), "Exact percentage conversion.");
        Require(Split.Calculate(2000) == new DiaryTargets(2000, 100, 250, 66.7), "Recalculate after calorie edit.");
        Require(MacroSplit.FromGrams(Split.Calculate(1800)!.Value) == Split, "Rebuild from grams.");
        Require(Split.Calculate(null) is null && Split.Calculate(double.PositiveInfinity) is null &&
            new MacroSplit(80, 40).Calculate(2000) is null, "Reject unusable splits.");
        var next = Split;
        for (int i = 0; i < 3; i++)
        for (int value = -5; value <= 105; value++)
        {
            next = next.Move(i, value);
            Require(next.IsValid && next.Protein + next.Carbs + next.Fat == 100 &&
                new[] { next.Protein, next.Carbs, next.Fat }[i] == Math.Clamp(value, 1, 98), "Slider rebalance.");
        }
        Console.WriteLine("Android linked targets passed for rounding, slider boundaries and recalculation.");
    }

    private static void CheckWater()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            foreach (string locale in new[] { "en-US", "fr-CA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(locale);
                foreach (var unit in Enum.GetValues<WaterUnit>())
                for (int ml = 1; ml <= WaterEntry.MaxMillilitres; ml++)
                    Require(unit.TryRead(unit.Input(ml), WaterEntry.MaxMillilitres, out var actual) && actual == ml, "Lossless water edit.");
                Require(WaterUnit.Cups.Input(237) == "1" && WaterUnit.FluidOunces.Input(237) == "8",
                    "Reopen US presets without displaying conversion noise.");
                Require(WaterUnit.Cups.TryRead("1", 9999, out var cup) && cup == 237 &&
                    WaterUnit.FluidOunces.TryRead("8", 9999, out var oz) && oz == cup, "US cup and ounces.");
                Require(!WaterUnit.Millilitres.TryRead("0", 9999, out _) && !WaterUnit.Litres.TryRead("10", 9999, out _)
                    && !WaterUnit.Cups.TryRead("x", 9999, out _) && !WaterUnit.Cups.TryRead("-3", 9999, out _), "Input bounds.");
            }
        }
        finally { CultureInfo.CurrentCulture = saved; }
        Console.WriteLine("Android water units passed for every supported amount in two locales.");
    }

    private static DiaryEntry Food(DateOnly day, string name, double? energy, double? sodium, string meal = "Lunch") =>
        new(0, day, meal, name, 100, null, new Nutrition(energy, 10, 20, 3)
        {
            Details = new NutritionDetails { Sodium = sodium }
        });

    private static void CheckHistory(string folder)
    {
        var date = First;
        string path = Path.Combine(folder, "timeline.sqlite");
        var diary = new DiaryStore(path) { PlanDay = () => date };
        var original = new ProfileSettings(Split.Calculate(1800)!.Value, default, WaterGoal: 2000, Split: Split, Unit: WaterUnit.Cups);
        diary.SaveProfileSettings(default, original);
        diary.Save(Food(date, "Day one", 1900, null));
        diary.SaveWater(new WaterEntry(0, date, 237, 90));
        diary.SaveDashboardSettings(new DashboardSettings { Focus = DailyFocus.Protein });
        date = First.AddDays(1);
        var revised = original with { Targets = Split.Calculate(2200)!.Value };
        diary.SaveProfileSettings(original, revised);
        diary.SaveWaterGoal(2400);
        diary.Save(Food(date, "Day two", 2100, 100));
        diary.Save(Food(date.AddDays(1), "Missing calories", null, 0));
        var past = diary.ReadDailyOverview(First, date);
        Require(past.Food.Calories.Target == 1800 && past.Water.Goal == 2000 && past.Water.Unit == WaterUnit.Cups &&
            past.Water.Entries.Single().Amount == "1 cup", "Historical water and nutrition targets.");
        Require(diary.ReadPlanHistory().Count == 2 && diary.ReadPlanHistory()[0].Plan.Water == 2400 &&
            diary.ReadDayWithTargets(date).Targets == revised.Targets, "One plan per day.");
        Require(diary.ReadMealPlan(First).Targets == original.Targets && diary.ReadMealPlan(date.AddDays(1)).Targets == revised.Targets &&
            diary.ReadMealPlanWeek(new(First, date)).Select(d => d.Plan.Targets).SequenceEqual([original.Targets, revised.Targets]),
            "Planning and diary agree.");
        var week = diary.ReadWeek(date.AddDays(1));
        Require(week.ChangingCalories && week.CalorieTarget is null && week.CalorieTargetSummary!.StartsWith("1 at or below · 1 above"),
            "Mixed week compares daily targets, never a misleading flat line.");
        var comparisons = TargetComparison.ForWeek(week);
        Require(comparisons[0].Coverage == "2 days" && comparisons[0].Averages == "2000 kcal / 2000 kcal" &&
            comparisons[^1].Coverage == "1 day", "Pair only recorded dates with usable totals.");
        Require(TargetComparison.FocusText(DailyFocus.Protein, past.Food, past.Water, true)!.EndsWith("80 g left"),
            "Focus uses the displayed day's own target.");
        Require(diary.ReadWeeklyReport(date).Water.Single().Value == "1 cup", "Report unit.");
        using (var linkedArchive = new MemoryStream())
        {
            diary.ExportBackup(linkedArchive, folder, DateTimeOffset.UnixEpoch);
            linkedArchive.Position = 0;
            using var linked = DiaryStore.PrepareAndroidBackup(linkedArchive, folder);
            var copy = new DiaryStore(Path.Combine(folder, "linked.sqlite")) { PlanDay = () => date };
            copy.RestoreAndroidBackup(linked, folder, null);
            var saved = copy.ReadProfileSettings();
            Require(linked.Summary.Split == Split && saved == revised with { WaterGoal = 2400 } &&
                copy.ReadPlanHistory().SequenceEqual(diary.ReadPlanHistory()), "Restore a currently linked plan, including water.");
            var updated = saved with { Targets = saved.Split!.Value.Calculate(2000)!.Value };
            copy.SaveProfileSettings(saved, updated);
            Require(copy.ReadTargets() == new DiaryTargets(2000, 100, 250, 66.7) &&
                copy.ReadDayWithTargets(First).Targets == original.Targets, "A restored split stays editable and preserves previous dates.");
        }
        date = date.AddDays(1);
        diary.Import(new WindowsBackup([], new DiaryTargets(2100, null, null, null)), useTargets: true);
        Require(diary.ReadProfileSettings().Split is null && diary.ReadPlanHistory()[1].Plan.Split == Split,
            "Imported absolute values detach percentages without rewriting history.");
        try
        {
            diary.SaveProfileSettings(revised, revised with { Targets = Split.Calculate(2250)!.Value });
            throw new Exception("A stale percentage editor must not overwrite the import.");
        }
        catch (InvalidOperationException) { }
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(archive, folder);
        Require(prepared.Summary.PlanCount == 3 && prepared.Summary.Unit == WaterUnit.Cups, "Preview plan history.");
        var restored = new DiaryStore(Path.Combine(folder, "restore.sqlite"));
        restored.RestoreAndroidBackup(prepared, folder, null);
        Require(restored.ReadPlanHistory().SequenceEqual(diary.ReadPlanHistory()) &&
            restored.ReadProfileSettings() == diary.ReadProfileSettings() && restored.ReadDashboardSettings().Focus == DailyFocus.Protein &&
            restored.ReadWaterDay(First).Millilitres == 237, "Android restore retains settings, history and entries.");
        Console.WriteLine("Android dated goals passed for mixed weeks, planning, focus, Windows imports, and Android restore.");
    }

    private static void CheckSources(string folder)
    {
        var diary = new DiaryStore(Path.Combine(folder, "sources.sqlite"));
        diary.SaveHealthAdvisorSettings(new(new(true, 120), default, new(true, 15)));
        diary.Save(Food(First, "A", 300, 10));
        diary.Save(Food(First, "B", 200, 150, "Dinner"));
        diary.Save(Food(First, "Zero", 100, 0));
        diary.Save(Food(First, "Missing", 150, null));
        diary.Save(Food(First, "Draft", 200, 800), EntryDestination.Draft);
        var health = diary.ReadHealthOverview(First);
        var report = NutrientSources.Describe(health, health.Nutrients.First().Goal, null);
        Require(report.Foods.Count == 4 && report.Foods[0].Name == "B" && report.Foods[0].Share == 150d / 160 &&
            report.Foods[2].Value == 0 && !report.Foods[3].HasShare && report.Reference!.Contains("40 mg over") &&
            report.Total.Contains("Known"), "Rank portions by known amounts and keep missing values separate.");
        var lunch = NutrientSources.Describe(health, health.Nutrients.First().Goal, "Lunch");
        Require(lunch.Foods.Count == 3 && lunch.Reference is null, "No daily limits on one meal.");
        var missing = NutrientSources.Describe(health, health.Nutrients[1].Goal, null);
        Require(missing.Total.Contains("Unavailable") && missing.Foods.All(row => row.Value is null && !row.HasShare),
            "An entirely unknown nutrient cannot produce a zero total or shares.");
        var carbs = NutrientSources.Describe(health, health.Nutrients.Last().Goal, "Dinner");
        Require(carbs.Reference!.Contains("5 g over"), "Meal-specific carb reference.");
        var day = DiaryDaySummary.Create([Food(First, "Unreported", null, 0)], new DiaryTargets(2000, null, null, null));
        Require(TargetComparison.FocusText(DailyFocus.Calories, day, new WaterDay([], null), false)!.Contains("0 of 1"),
            "Missing data cannot imply a full amount left.");
        Console.WriteLine("Android food contributions passed for meal scopes, missing data, zero values and drafts.");
    }

    private static void CheckUpgrade(string folder)
    {
        var date = First;
        var path = Path.Combine(folder, "legacy.sqlite");
        var diary = new DiaryStore(path) { PlanDay = () => date };
        diary.SaveTargetEdits(default, new(1900, null, null, null));
        Execute("DELETE FROM settings WHERE key GLOB 'day_plan_*';");
        diary.SaveWaterGoal(1250);
        Require(diary.ReadPlanHistory()[1].Start == DateOnly.MinValue && diary.ReadDayWithTargets(First.AddDays(-5)).Targets.Calories == 1900 &&
            diary.ReadWaterDay(First.AddDays(-1)).Goal is null, "Upgrade remembers previous undated values.");
        date = First.AddDays(-1);
        try
        {
            diary.SaveWaterGoal(1325);
            throw new Exception("Changing goals with the device date set behind the latest plan should require review.");
        }
        catch (InvalidOperationException) { }
        Require(diary.ReadProfileSettings().WaterGoal == 1250 && diary.ReadPlanHistory().Count == 2,
            "A clock conflict rolls back both the live change and its history.");
        for (int i = 1; i <= 34; i++)
        {
            date = First.AddDays(i);
            diary.SaveWaterGoal(1250 + i);
        }
        var firstPage = diary.ReadPlanHistory().Take(30).ToArray();
        var earlier = diary.ReadPlanHistory(firstPage[^1].Start);
        Require(earlier.Count == 6 && firstPage.Concat(earlier).Select(p => p.Start).Distinct().Count() == 36, "Page through old plans.");
        Execute("UPDATE settings SET value = '{bad' WHERE key = 'day_plan_2026-12-14';");
        try
        {
            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
            archive.Position = 0;
            using var bad = DiaryStore.PrepareAndroidBackup(archive, folder);
            throw new Exception("Damaged historical data was accepted.");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("Android history upgrade, paging and corrupt archive rejection passed.");

        void Execute(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
