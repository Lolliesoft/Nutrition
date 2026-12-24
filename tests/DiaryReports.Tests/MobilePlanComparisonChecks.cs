using CalorieContext.Mobile;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

internal static class MobilePlanComparisonChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Planned vs. actual: " + message);
    }

    private static void CheckAdvisorReview(string path)
    {
        var end = new DateOnly(2026, 12, 20);
        var diary = new DiaryStore(path) { PlanDay = () => end };
        AdvisorReview Snapshot() => diary.ReadAdvisorReview(end).Review;
        diary.SaveHealthAdvisorSettings(new(new(false, 1300), new(true, null), new(false, 80), new(false, 800, 900, 40)));
        Check(Snapshot().Rules.Length == 0 && ReviewRule.FromProfile(new(SodiumBudget: 1700, CalciumTarget: 900)).Length == 0,
            "Disabled and unconfigured Advisor checks cannot introduce limits");
        var prefs = ReportPreferences.Empty.WithGoal(4, "900", true).WithGoal(12, "750", false);
        diary.WithReports(s => s.Save(prefs, s.Read()));
        var settings = new HealthAdvisorSettings(new(true, 900), new(false, 18), new(true, 45), new(true, 600, null, 44));
        diary.SaveHealthAdvisorSettings(settings);
        var empty = Snapshot();
        Check(empty.Rules.Length == 5 && empty.Results(1, false).All(r => r.Readings.Length == 0 && r.Average == null)
            && empty.Rules.Count(r => r.Difference != null) == 2, "Coalesce equal limits, explain a goal above a limit, no empty totals");
        void Log(int age, double? sodium, string meal = "Lunch", bool plan = false)
        {
            var body = new Nutrition(175, 10, 25, 4) { Details = new NutritionDetails { Sodium = sodium, Potassium = 145 } };
            diary.Save(new DiaryEntry(0, end.AddDays(-age), meal, meal == "Lunch" ? "Soup" : "Toast", 100, null, body),
                plan ? EntryDestination.Draft : EntryDestination.Diary);
        }
        Log(0, 400);
        Log(0, 350, "Breakfast");
        Log(0, 200, plan: true);
        Log(1, 1000);
        Log(1, null, "Breakfast");
        Log(2, 0);
        Log(3, 1050);
        Log(6, 1000);
        Log(7, 100);
        Log(13, 200);
        Log(14, 300);
        Log(29, 400);
        Log(30, 500);
        Log(59, 600);
        Log(60, 2000);
        Log(-1, 1800);
        var review = Snapshot();
        ReviewResult Salt(int days, bool preview = false) => review.Results(days, preview).Single(x => x.Rule.Field.Index == 4);
        Check(Salt(1) is { Average: 750, Met: 1, Rule.Source: ReviewSource.Personal | ReviewSource.Advisor } &&
            Salt(1, true) is { Average: 950, Over: 1 } &&
            Salt(1, true).Readings.Single().Foods.Count(f => f.Planned) == 1 && review.PlannedCount == 1,
            "Remaining plan and logged foods with overlapping ids are counted exactly once");
        Check(review.Results(1, false).Single(r => r.Rule.PerMeal) is { Complete: 2, Met: 2 } &&
            review.Results(1, true).Single(r => r.Rule.PerMeal) is { Complete: 2, Met: 1, Over: 1 } &&
            review.Results(1, false).Single(r => r.Rule.Field.Index == 1).Average == 20,
            "Per-meal and daily targets have separate totals");
        var week = Salt(7, true);
        Check(week is { Complete: 4, Incomplete: 1, Met: 2, Average: 700, PreviousAverage: 150, PreviousComplete: 2, Comparison: not null }
            && week.Readings.Single(r => r.Day == end.AddDays(-1)) is { Over: true, Balance.Total: null, Balance.Met: null }
            && week.Pattern!.Contains("Soup") && week.Missing!.Contains("Toast") && review.LoggedDays(7) == 5,
            "History uses only complete totals even when the known subtotal exceeds the limit. Measured zero counts.");
        Check(Salt(30) is { Complete: 8, Incomplete: 1, PreviousAverage: 550, PreviousComplete: 2 }
            && review.LoggedDays(30) == 9 && Salt(30).Readings.All(x => x.Foods.All(f => !f.Planned)),
            "30-day comparison excludes drafts, future, day 61 and unlogged days");
        var gap = week.Readings.SelectMany(r => r.Foods).Single(p => p.Value(week.Rule) == null);
        var correction = diary.WithCorrections(c => c.Review(c.Read(gap.Food.Id), week.Rule.Field, 30, false));
        diary.WithCorrections(c => c.Apply(correction, []));
        Check(Snapshot().Results(7, false).Single(r => r.Rule.Field.Index == 4) is { Complete: 5, Missing: null }
            && week.Incomplete == 1 && diary.ReadDailyGoals().SequenceEqual(prefs.Goals), "Refresh after correction leaves goals and original snapshot intact");
        using var backup = new MemoryStream();
        var folder = Path.GetDirectoryName(path)!;
        diary.ExportBackup(backup, folder, DateTimeOffset.UtcNow);
        backup.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(backup, folder);
        var restored = new DiaryStore(Path.Combine(folder, "review-restored.db")) { PlanDay = () => end };
        restored.RestoreAndroidBackup(prepared, folder, null);
        var copied = restored.ReadAdvisorReview(end).Review;
        Check(copied.Rules.SequenceEqual(review.Rules)
            && copied.Results(1, true).Single(r => r.Rule.Field.Index == 4).Average == 950
            && copied.Results(7, false).Single(r => r.Rule.Field.Index == 4).Complete == 5,
            "Backup restore regenerates the checks from settings, logs, corrections and remaining plans");
        var all = new AdvisorReview(DateOnly.MinValue, NutritionField.Additional.Select(f => new PersonalGoal(f.Index, 50, false)),
            [new(4, 80, true)], null, [], []);
        Check(all.Results(30, false).Length == 21 && all.Rules.All(r => r.Difference == null),
            "Compatible minimum and maximum can coexist and the earliest date is valid");
        var planned = new RecordedPortion(1, "Breakfast", "Toast", Enumerable.Repeat<double?>(5, 24).ToArray(), 0);
        var planOnly = new AdvisorReview(end, prefs.Goals, [], 20, [], [planned]);
        Check(planOnly.Results(1, false).All(r => r.Average == null) &&
            planOnly.Results(1, true).All(r => r.Average == 5 && r.Readings.Single().Foods.Single().Planned) &&
            planOnly.Results(30, true).All(r => r.Complete == 0 && r.Comparison == null),
            "A plan-only date is unrated outside the projected day");
        var mixed = new AdvisorReview(end, [], [new(2, 15, true)], 8,
            new() { [end] = [planned, planned with { Meal = "Lunch", Id = 2 }],
                [end.AddDays(-7)] = [planned] }, []);
        Check(mixed.Results(7, false).Single(r => r.Rule.PerMeal) is { Average: 5, Complete: 2, Comparison: null } &&
            mixed.Results(7, false).Single(r => !r.Rule.PerMeal) is { Average: 10, Complete: 1, Comparison: null },
            "A daily budget and a per-meal budget do not merge. One prior day cannot establish a comparison");
        Console.WriteLine("v0.7.241–250 Advisor review, meal budgets, projection, coverage, correction, history and backup passed.");
    }

    private static void CheckSharedNutrientLimits(string path)
    {
        var day = new DateOnly(2026, 12, 23);
        var diary = new DiaryStore(path) { PlanDay = () => day };
        var sodium = DiaryNutrient.Optional.Single(n => n.Name == "Sodium");
        diary.SaveDiaryNutrients([sodium, DiaryNutrient.Optional.Single(n => n.Name == "Saturated fat"),
            DiaryNutrient.Optional.Single(n => n.Name == "Potassium")]);
        diary.SaveDashboardSettings(new() { AdvisorAlerts = false });
        var advisor = new HealthAdvisorSettings(new(true, 250), new(true, 10), new(true, 30), new(true, 700, null, 40));
        diary.SaveHealthAdvisorSettings(advisor);
        var food = new DiaryEntry(0, day, "Lunch", "Soup", 100, null, new Nutrition(170, 10, 20, 5)
        {
            Details = new NutritionDetails { Sodium = 250, SaturatedFat = 3, Potassium = 400 }
        });
        diary.Save(food);
        diary.Save(food with { Name = "Planned soup", Meal = "Dinner" }, EntryDestination.Draft);

        var overview = diary.ReadDailyOverview(day, day);
        var review = diary.ReadAdvisorReview(day).Review;
        Check(NutritionField.Additional.Where(DailyNutrientTarget.DefaultMaximum).Select(f => f.Name)
                .SequenceEqual(["Sodium", "Saturated fat", "Cholesterol"]) &&
            diary.ReadDisplayGoals().Select(g => g.Nutrient.Name).SequenceEqual(["Sodium", "Saturated fat", "Potassium"]),
            "Only the three requested personal targets default to limits. The picker includes active Advisor nutrients without macros.");
        Check(overview.ConsumedReview == null && overview.Food.Protein.Target == null && overview.Food.Carbs.Target == null
            && review.Rules.Any(r => r.PerMeal) && review.Rules.Any(r => r.Field.Name == "Protein"),
            "Hiding Advisor alerts leaves the daily nutrient limits available. Meal carbs and kidney protein do not replace macro targets.");
        foreach (bool projected in new[] { false, true })
        {
            var totals = projected ? overview.Projection! : overview.Food;
            var results = review.Results(1, projected);
            foreach (var extra in totals.ExtraNutrients)
            {
                var reading = results.Single(r => r.Rule.Field.Name == extra.Nutrient.Name).Readings.Single();
                Check(extra.Balance == reading.Balance && reading.Balance.Target is { Maximum: true }
                    && diary.ReadGoalDay(day, extra.Nutrient, projected).Balance == reading.Balance,
                    $"Dashboard, nutrient detail and Nutrition review share {extra.Name} totals and limits (projected={projected}).");
            }
            var salt = totals.ExtraNutrients.Single(n => n.Nutrient == sodium).Balance!.Value;
            Check(salt.Target == new PersonalGoal(4, 250, true) && salt.Total == (projected ? 500 : 250)
                && DiaryProgress.From(salt).OverTarget == projected,
                "Exactly meeting the Advisor limit keeps the normal bar. The remaining draft exceeds it only in Projected.");
        }
        Check(diary.ReadDailyGoals().Length == 0, "Reading Advisor controls must not create personal targets.");
        var fractional = NutrientBalance.From(NutritionField.Food[4], new(4, 0.3, true), [0.1, 0.2]);
        Check(fractional is { Status: "At limit", Met: true, Gap: 0, OverLimit: false }
            && !DiaryProgress.From(fractional).OverTarget && !new ReviewReading(day, null, fractional, []).Over
            && !fractional.Add(null).OverLimit && fractional.Add(0.01).OverLimit,
            "Decimal servings at the limit keep the text, bar, review and partial totals in agreement.");
        var swap = diary.ReadSwap(new(diary.ReadDay(day).Single(), EntryDestination.Diary))!;
        var swapSodium = SwapGoal.PersonalChoices(swap).Single(g => g.Field?.Name == "Sodium");
        Check(swapSodium.Personal?.Balance.Target == new PersonalGoal(4, 250, true) && !swapSodium.Higher,
            "Meal breakdown alternatives use the same Advisor-only sodium limit as the Dashboard.");

        var large = day.AddDays(-1);
        diary.Save(food with { Day = large, Nutrition = food.Nutrition with
            { Details = food.Nutrition.Details with { Sodium = 141534.03 } } });
        var high = diary.ReadGoalDay(large, sodium, false).Balance;
        Check(high.Total == 141534.03 && high.Fraction == 1 && DiaryProgress.From(high).OverTarget
            && diary.ReadDailyOverview(large, day).Food.ExtraNutrients[0].Balance == high,
            "A large serving caps the displayed bar without clipping its sodium total.");
        diary.Save(food with { Day = large, Name = "Unknown sodium", Nutrition = new(50, 0, 10, 1) });
        var partial = diary.ReadGoalDay(large, sodium, false).Balance;
        Check(partial is { Known: 141534.03, Reported: 1, Count: 2, Total: null, Fraction: null }
            && diary.ReadDailyOverview(large, day).Food.ExtraNutrients[0].Balance == partial,
            "Missing sodium remains unknown even when the known subtotal already exceeds the limit.");

        void Personal(string amount, bool maximum, int expectedLimit)
        {
            var prefs = ReportPreferences.Empty.WithGoal(4, amount, maximum);
            diary.WithReports(s => s.Save(prefs, s.Read()));
            var rows = diary.ReadAdvisorReview(day).Review.Rules.Where(r => r.Field.Name == "Sodium").ToArray();
            var tile = diary.ReadDailyOverview(day, day).Food.ExtraNutrients[0];
            var balance = tile.Balance;
            var active = DailyNutrientTarget.ForReview(4, rows);
            Check(active != null && active == tile.DailyTarget && active == diary.ReadGoalDay(day, sodium, true).DailyTarget
                && active.Target.Amount == expectedLimit && active.Target.Maximum
                && active.Source == (maximum && amount == "250" ? ReviewSource.Advisor | ReviewSource.Personal
                    : maximum && amount == "200" ? ReviewSource.Personal : ReviewSource.Advisor)
                && diary.ReadDisplayGoals().Single(g => g.Field == 4) == active.Target,
                "Identical sources, differing limits and personal minimums resolve the same way across all displays.");
            Check(balance?.Target == new PersonalGoal(4, expectedLimit, true)
                && diary.ReadGoalDay(day, sodium, false).Balance == balance
                && diary.ReadDailyGoals().SequenceEqual(prefs.Goals) && diary.ReadHealthAdvisorSettings().Sodium == advisor.Sodium,
                $"Respect the active upper limit without changing the saved {prefs.Goals.Single().Label} or Advisor setting.");
            Check(prefs.Goals.Single() == new PersonalGoal(4, 250, true)
                ? rows.Single().Source == (ReviewSource.Personal | ReviewSource.Advisor)
                : rows.Length == 2 && rows.Any(r => r.Target == prefs.Goals.Single()) && rows.Any(r => r.Source == ReviewSource.Advisor),
                "Nutrition review merges matching limits and retains distinct goals and limits.");
        }
        Personal("250", true, 250);
        Personal("200", true, 200);
        Personal("375", true, 250);
        Personal("150", false, 250);
        diary.SaveHealthAdvisorSettings(advisor with { Sodium = new(false, 250) });
        Check(diary.ReadGoalDay(day, sodium, false).Balance.Target == new PersonalGoal(4, 150, false),
            "Disabling the Advisor limit exposes the original personal minimum.");
        diary.WithReports(s => s.Save(ReportPreferences.Empty, s.Read()));
        Check(diary.ReadDailyOverview(day, day).Food.ExtraNutrients[0].Balance is { Target: null, Fraction: null }
            && diary.ReadAdvisorReview(day).Review.Rules.All(r => r.Field.Name != "Sodium"),
            "No stale limit remains after removing both sources.");
        Console.WriteLine("Android v0.7.361 shared daily limits passed for the dashboard, Nutrition review, detail and projection.");
    }

    private static void CheckDailyTargetDetails(string path)
    {
        var day = new DateOnly(2026, 12, 23);
        var diary = new DiaryStore(path) { PlanDay = () => day };
        var sodium = DiaryNutrient.Optional.Single(n => n.Name == "Sodium");
        diary.SaveDiaryNutrients([sodium]);
        diary.SaveHealthAdvisorSettings(new(new(true, 250), default, default, default));
        var preferences = ReportPreferences.Empty.WithGoal(4, "200", true);
        diary.WithReports(store => store.Save(preferences, store.Read()));
        var target = diary.ReadNutrientTargets().Single();
        Check(target is { Source: ReviewSource.Personal, Target.Amount: 200, Other.Amount: 250 },
            "The nutrient picker must use the effective target and retain the second limit.");
        var food = new DiaryEntry(0, day, "Lunch", "Missing", 100, null, new Nutrition(70, 5, 1, 3));
        diary.Save(food);
        diary.Save(food with { Name = "Unknown planned" }, EntryDestination.Draft);
        var projected = diary.ReadGoalDay(day, sodium, true);
        var rows = projected.Meals.Single().Foods;
        Check(rows.Length == 2 && rows.Single(f => !f.Planned).CanCorrect && !rows.Single(f => f.Planned).CanCorrect,
            "Open corrections only for missing values on logged foods, even if a planned portion has the same id.");
        DiaryNutrientTotal Tile(bool withPlan = false)
        {
            var overview = diary.ReadDailyOverview(day, day);
            return (withPlan ? overview.Projection! : overview.Food).ExtraNutrients.Single();
        }
        Check(Tile() is { Amount: "—", DailyStatus: null, Balance.Fraction: null }
            && Tile().DailyDescription.Contains("Amount unavailable"), "An unavailable amount cannot imply a full allowance.");
        var correction = diary.WithCorrections(c => c.Review(c.Read(rows.Single(f => !f.Planned).Entry.Id),
            target.Target.Nutrient, 190, false));
        diary.WithCorrections(c => c.Apply(correction, []));
        Check(Tile() is { DailyStatus: "10 mg left", Balance.Total: 190 } && Tile().DailyDescription.Contains("Personal")
            && Tile(true) is { DailyStatus: null, Balance.Total: null, Balance.Known: 190 }
            && Tile(true).DailyDescription.Contains("Known subtotal") && !Tile(true).DailyDescription.Contains("left"),
            "A correction restores the consumed balance, while missing planned data keeps the projection incomplete.");
        diary.Save(food with { Name = "Known plan", Nutrition = food.Nutrition with
            { Details = food.Nutrition.Details with { Sodium = 15 } } }, EntryDestination.Draft);
        Check(Tile(true) is { DailyStatus: "Already over limit", Balance.Fraction: null }
            && Tile().DailyStatus == "10 mg left", "An over-limit subtotal is labelled without claiming a complete bar.");
        Check(PlanMetric.Protein.BalanceText(new(new(40, 1, 1), 50)) == "10 g left"
            && PlanMetric.Fat.BalanceText(new(new(26, 2, 2), 25)) == "1 g over"
            && PlanMetric.Carbs.BalanceText(new(new(26, 1, 2), 25)) == null,
            "Only complete macros show a remaining or over-target amount.");
        Check(!DiaryMetricLayout.Stack(310, 1) && DiaryMetricLayout.Stack(310, 1.4)
            && !DiaryMetricLayout.Stack(310, 1.4, 2) && !DiaryMetricLayout.Stack(250, 1, 3, true)
            && DiaryMetricLayout.Stack(250, 1) && !DiaryMetricLayout.Stack(150, 2, 1)
            && !DiaryMetricLayout.StackWater(310, 1) && DiaryMetricLayout.StackWater(310, 2),
            "Scaled labels or narrow columns reflow without stacking a single nutrient or the usual three-column layout.");
        Console.WriteLine("Android v0.7.363–364 daily balances, corrections and responsive nutrient layouts passed.");
    }

    private static void CheckDailyGoals(string path)
    {
        var day = new DateOnly(2026, 12, 19);
        var diary = new DiaryStore(path) { PlanDay = () => day };
        var prefs = ReportPreferences.Empty.WithGoal(4, "900", true).WithGoal(11, "800", false)
            .WithGoal(19, "50", false);
        diary.WithReports(x => x.Save(prefs, x.Read()));
        var goals = diary.ReadDailyGoals();
        Check(goals.SequenceEqual(prefs.Goals), "The diary reads the exact goals from Reports");
        var slots = goals.Select(GoalBaseline.FieldFor).ToArray();
        diary.SaveDiaryNutrients(slots);
        Check(NutritionField.Additional.All(n => GoalBaseline.FieldFor(new(n.Index, 1, false)).Name == n.Name),
            "Each of the twenty slots maps to its report field");
        Check(diary.ReadDailyOverview(day, day).Food.ExtraNutrients.All(r => r.Balance is { Fraction: null, Met: null }),
            "An empty date is unrated");
        static Nutrition Facts(double? sodium, double? calcium, double? vitaminC = null) =>
            new Nutrition(250, 10, 30, 10) { Details = default(NutritionDetails) with
                { Sodium = sodium, Calcium = calcium, VitaminC = vitaminC } };
        var original = new DiaryEntry(0, day, "Breakfast", "Milk", 100, null, Facts(300, 200, 0));
        diary.Save(original);
        diary.Save(original with { Meal = "Lunch", Name = "Soup", Nutrition = Facts(500, 300) });
        diary.Save(original with { Meal = "Dinner", Name = "Draft", Nutrition = Facts(200, 400, 50) }, EntryDestination.Draft);
        var overview = diary.ReadDailyOverview(day, day);
        Check(overview.Food.ExtraNutrients[0].Balance is { Total: 800, Met: true }
            && overview.Projection!.ExtraNutrients[0].Balance is { Total: 1000, Met: false, Fraction: 1 }
            && overview.Projection.ExtraNutrients[1].Balance is { Total: 900, Met: true }
            && overview.Projection.ExtraNutrients[2].Balance is { Known: 50, Reported: 2, Met: null }
            && overview.Food.Meals.First().ExtraNutrients[1].Contribution?.Contains("40") == true,
            "Consumed and projected remain distinct and use recorded zeroes");
        var detail = diary.ReadGoalDay(day, slots[0], true);
        Check(detail.Meals.Length == 3 && detail.Meals.SelectMany(m => m.Foods).Count(f => f.Planned) == 1
            && detail.Balance == overview.Projection!.ExtraNutrients[0].Balance && detail.Ideas.Length == 0,
            "Projected detail counts a pending draft once and does not suggest foods for a limit");
        var breakfast = diary.ReadDay(day).Single(f => f.Meal == "Breakfast");
        var edit = GoalBaseline.For(goals, diary.ReadEntryContext(day, EntryDestination.Diary, breakfast.Id));
        Check(edit[0].Including(Facts(180, 0)).After.Total == 680 && edit[2].Including(Facts(50, 30, 40)).After.Met == null,
            "Previewing an edit removes the saved serving without hiding missing values");
        var draft = diary.ReadMealPlan(day).Draft.Single();
        var plan = GoalBaseline.For(goals, diary.ReadEntryContext(day, EntryDestination.Draft, draft.Id));
        Check(plan[0].Including(Facts(100, 0)).After is { Total: 900, Met: true }
            && plan[0].Including(Facts(null, 200)).After.Met == null,
            "Editing a draft with an overlapping id retains the logged food");
        foreach (var (name, sodium, calcium, age) in new (string, double?, double, int)[] {
            ("Marked", 30, 300, 1), ("Too salty", 140, 300, 1), ("No sodium", null, 300, 1),
            ("Old snack", 10, 300, 91), ("Unlogged future", 3, 300, -1),
            ("Cereal", 30, 200, 2), ("Cereal", 30, 290, 5), ("Spinach", 40, 100, 6) })
            diary.Save(original with { Day = day.AddDays(-age), Name = name, Nutrition = Facts(sodium, calcium) });
        diary.SetProblemFood(new("Manual:MARKED", "Marked"), true);
        var ideas = diary.ReadGoalDay(day, slots[1], false);
        Check(ideas.Ideas.Select(f => f.Name).SequenceEqual(["Cereal", "Spinach"]) &&
            ideas.Ideas[0].Day == day.AddDays(-5) && diary.ReadGoalDay(day, slots[1], true).Ideas.Length == 0 &&
            diary.ReadGoalDay(day, slots[2], false).Ideas.Length == 0, "Ideas filter limits, gaps, date, duplicate names and problem foods");
        var perServing = plan.Select(g => g.Including(Facts(50, 120))).ToArray();
        Check(ServingOptions.Closest(perServing, 11) == 2 && ServingOptions.Closest(perServing, 4) == null
            && ServingOptions.Closest(plan.Select(g => g.Including(Facts(20, 135))).ToArray(), 11) == 2.25
            && ServingOptions.Closest(plan.Select(g => g.Including(Facts(20, 10))).ToArray(), 11) == 4
            && ServingOptions.Closest(plan.Select(g => g.Including(Facts(null, 120))).ToArray(), 11) == null,
            "Recipe quarter servings respect other limits and unknowns");
        var context = diary.ReadSwap(new(breakfast, EntryDestination.Diary))!;
        var calciumGoal = SwapGoal.PersonalChoices(context).Single(g => g.Field!.Name == "Calcium");
        FoodChoice Choice(int id, double? salt, double ca) => new(new CatalogFood(id, "Choice " + id, Facts(salt, ca)));
        var choices = context.Rank([Choice(1, 500, 720), Choice(2, 300, 250), Choice(3, null, 500),
            Choice(4, 250, 450), Choice(5, 250, 100)], calciumGoal, new HashSet<FoodFavorite>());
        Check(choices.Select(c => c.Name).SequenceEqual(["Choice 4", "Choice 2"]) &&
            !calciumGoal.Improves(breakfast.Nutrition, Facts(500, 510)), "Rank swaps by a smaller gap while checking limits");
        var cap = new HealthAdvisorSettings(new(true, 810), default, Kidney: new(true, null, null, 23));
        var guarded = SwapGoal.PersonalChoices(context with { Advisor = cap }).Single(g => g.Field!.Name == "Calcium");
        var active = GoalBaseline.For(GoalBaseline.AdvisorLimits(cap), diary.ReadDay(day));
        Check(!guarded.Improves(breakfast.Nutrition, Facts(320, 510)) &&
            ServingOptions.Closest(perServing.Concat(active.Select(a => a.Including(Facts(50, 120)))).ToArray(), 11) == null,
            "Advisor limits also constrain personal swap and recipe serving choices");
        diary.SaveHealthAdvisorSettings(cap);
        Check(diary.ReadGoalDay(day, slots[1], false).Ideas.Length == 0, "Apply Advisor limits to ideas");
        diary.SaveHealthAdvisorSettings(default);
        var folder = Path.GetDirectoryName(path)!;
        using var backup = new MemoryStream();
        diary.ExportBackup(backup, folder, DateTimeOffset.UtcNow);
        backup.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(backup, folder);
        var restored = new DiaryStore(Path.Combine(folder, "daily-goals-restored.db")) { PlanDay = () => day };
        restored.RestoreAndroidBackup(prepared, folder, null);
        var recovered = restored.ReadDailyOverview(day, day);
        Check(prepared.Summary.NutrientGoals == 3 && recovered.Food.ExtraNutrients.SequenceEqual(overview.Food.ExtraNutrients)
            && recovered.Projection!.ExtraNutrients.SequenceEqual(overview.Projection!.ExtraNutrients)
            && restored.ReadGoalDay(day, slots[1], false).Ideas.SequenceEqual(ideas.Ideas),
            "Restore preserves selected nutrients, goals, recorded and planned contributions and filtered ideas");
        diary.WithReports(s => s.Save(prefs.WithoutGoal(11), prefs));
        Check(!diary.TrySwapFood(context, choices[0].Portion) && diary.ReadDay(day).Count == 2
            && diary.ReadDailyOverview(day, day).Food.ExtraNutrients[1].Balance?.Target == null,
            "Stale swaps are rejected and target changes refresh without reassigning slots");
        Console.WriteLine("v0.7.231–240 dashboard goals, meal shares, projection, portion impact, ideas, swaps and recipes passed.");
    }

    private static void CheckMonthlyDiary(string path)
    {
        var selected = new DateOnly(2024, 2, 29);
        var comparison = new DateOnly(2026, 12, 31);
        var diary = new DiaryStore(path) { PlanDay = () => comparison };
        var body = new Nutrition(80, 0, 10, 3)
        {
            Details = new NutritionDetails(0, 0, 12, 70, 2.4, 7, 1, 5, 80, 6, 200, 60, 32, 1, 10)
                { VitaminB12 = .6, VitaminC = 15, Copper = .2, Manganese = 1.5, TotalFolate = 12 }
        };
        var food = new DiaryEntry(0, selected, "Breakfast", "Report-only cereal", 100, null, body);
        diary.Save(food);
        diary.Save(food with { Name = "Report-only sauce", Meal = "Dinner", Nutrition = body with
            { Details = body.Details with { Sodium = null, VitaminD = null } } });
        var next = selected.AddDays(1);
        diary.Save(food with { Day = next, Nutrition = body with { Details = body.Details with { Sodium = 0 } } });
        diary.Save(food with { Day = comparison, Nutrition = body.Scale(2) });
        diary.Save(food with { Day = next.AddDays(90), Name = "Outside both ranges" });
        diary.SaveWater(new(0, comparison, 550, 480));
        var window = CalorieContext.Core.MonthWindow.Custom(selected, next, comparison, comparison);
        var report = diary.ReadNutritionReport(window);
        Check(report.Days.Length == 2 && report.ComparisonDays.Length == 1 && report.Metrics.Length == 25,
            "Disjoint dates work in either order without reading the intervening years");
        var row = report.Metrics.Single(x => x.Name == "Sodium");
        Check(row is { Logged: 0, LoggedDays: 1, MissingDays: 1, Previous: 140, ComparisonMissingDays: 0 } &&
            report.Metrics.Single(x => x.Name == "Protein") is { Logged: 0, LoggedDays: 2, MissingDays: 0 } &&
            report.Metrics.Single(x => x.Name == "Water") is { Previous: 550, Logged: null, HasGaps: false },
            "A zero counts, a missing value excludes only that nutrient and water counts independently");
        Check(report.Metrics.Single(x => x.Name == "Vitamin D") is { LoggedDays: 1, MissingDays: 1 } &&
            report.Metrics.Single(x => x.Name == "Vitamin C").Logged == 22.5 &&
            report.Metrics.Single(x => x.Name == "Total folate").Logged == 18 &&
            report.Metrics.Single(x => x.Name == "Cholesterol").Logged == 18 &&
            report.Metrics.Single(x => x.Name == "Saturated fat").Logged == 0 &&
            report.Metrics.Single(x => x.Name == "Selenium").Logged == 15,
            "Nutrient totals use recorded portions by day before averaging");
        var missing = report.GapDays("Sodium", false).Single();
        Check(missing.Date == selected && !report.GapDays("Sodium", true).Any() &&
            missing.Gaps is [{ Meal: "Dinner", Name: "Report-only sauce" }] && missing.Gaps[0].Missing.Length == 2,
            "Identify only the food, day and meal missing the amount");
        var doc = ReviewDocument.Monthly(report);
        Check(doc.Tables[0].Rows.Single(r => r[0] == "Sodium (mg)")[4] == "1 / 0" &&
            !doc.Tables.SelectMany(t => t.Rows).SelectMany(x => x).Any(s => s.Contains("Report-only")) &&
            doc.Title == "Nutrition comparison" && doc.Subtitle.Contains("2026") && doc.Dates.Contains("2024"),
            "PDF includes gaps and both date ranges without food names");
        var reversed = diary.ReadNutritionReport(CalorieContext.Core.MonthWindow.Custom(next, next, selected, next));
        Check(reversed.ComparisonDays.Length == 2 && reversed.GapDays("Sodium", true).Single().Date == selected &&
            reversed.Metrics.Single(x => x.Name == "Sodium") is { PreviousDays: 1, LoggedDays: 1, ComparisonMissingDays: 1 },
            "Overlapping periods do not double count entries");
        var update = diary.ReadDay(selected).Single(e => e.Meal == "Dinner");
        diary.Save(update with { Nutrition = body });
        var fresh = diary.ReadNutritionReport(window);
        Check(!fresh.GapDays("Sodium", false).Any() && fresh.Metrics.Single(x => x.Name == "Sodium") is
            { Logged: 70, LoggedDays: 2, MissingDays: 0 }, "Reopening a report reflects the edited food");
        Console.WriteLine("Android v0.7.208–211 diary dates, food gaps, recorded nutrients, PDF privacy, overlapping ranges and changes passed.");
    }


    private static void CheckCorrections(string folder)
    {
        var day = new DateOnly(2026, 11, 12);
        var diary = new DiaryStore(Path.Combine(folder, "edits.db")) { PlanDay = () => day };
        var body = new Nutrition(230, 12, 34, 6)
        {
            Details = new NutritionDetails { VitaminC = 5, VitaminB12 = .7, TotalFolate = 33, Copper = .125, Manganese = .75 }
        };
        var food = new DiaryEntry(0, day, "Lunch", "Test soup", 125, null, body);
        diary.Save(food);
        diary.Save(food with { Day = day.AddDays(-1), Meal = "Dinner" });
        diary.Save(food with { Day = day.AddDays(-2) });
        diary.Save(food with { Day = day.AddDays(-3), Grams = 95 });
        diary.Save(food with { Day = day.AddDays(-4), Nutrition = body with { Details = body.Details with { Sodium = 0 } } });
        diary.Save(food with { Day = day.AddDays(-5), Nutrition = body with { Calories = 120 } });
        diary.Save(food with { Day = day.AddDays(-5), Name = "Bread", Nutrition = body with { Details = body.Details with { Sodium = 50 } } });
        var field = NutritionField.Food.Single(f => f.Name == "Sodium");
        var window = MonthWindow.Custom(day.AddDays(-5), day, day.AddDays(-11), day.AddDays(-6));
        var before = diary.ReadNutritionReport(window);
        var info = NutrientInsights.For(before.Days, field);
        Check(NutritionField.Food.Select(f => f.Index).SequenceEqual(Enumerable.Range(0, 24)) &&
            info.Coverage is { Complete: 1, Logged: 6, MissingEntries: 5 } &&
            info.FrequentGaps.Single() is { Name: "Test soup", Entries: 5, Days: 5 } &&
            info.Readings.Single().Amount == 0 && info.Contributors.Single() is { Name: "Bread", Share: 1 },
            "Missing and zero differ, including a partially logged day");
        Check(!DiaryCorrections.TryAmount("-1", out _) && !DiaryCorrections.TryAmount("NaN", out _) &&
            DiaryCorrections.TryAmount("0", out _) && !DiaryCorrections.TryAmount("", out _), "Validate amounts");
        long id = diary.ReadDay(day).Single().Id;
        var current = diary.WithCorrections(c => c.Read(id));
        Check(diary.WithCorrections(c => c.Review(current, field, 120, false)).Candidates.Length == 0, "Opt in only");
        var preview = diary.WithCorrections(c => c.Review(current, field, 120, true));
        Check(preview.Candidates.Length == 2, "Exact matches only");
        try { diary.WithCorrections(c => c.Apply(preview, [id])); Check(false, "Invalid selection accepted"); }
        catch (ArgumentException) { }
        var undo = diary.WithCorrections(c => c.Apply(preview, [preview.Candidates[0].Id], remember: true));
        var after = diary.ReadNutritionReport(window);
        var updated = NutrientInsights.For(after.Days, field);
        Check(updated.Coverage.Percent == 50 && updated.KnownTotal == 290 && updated.Contributors[0].Amount == 240 &&
            updated.LimitSummary(100)!.Contains("2 of 3") && updated.LimitSummary(null) == null &&
            NutrientInsights.CoverageFor(after.Days).Single(x => x.Field == field).MissingEntries == 3 &&
            diary.ReadDay(day.AddDays(-2)).Single().Nutrition.Details.Sodium == null, "Selected rows and complete days only");
        var transferPath = Path.Combine(folder, "corrected.json");
        using (var stream = File.Create(transferPath)) diary.ReadDiaryTransfer(day, day).Write(stream);
        var expected = body.Details with { Corrections = field.Flag, Sodium = 120 };
        var file = AndroidDiaryFile.Read(transferPath);
        Check(WindowsBackup.ToNutrition(file.Entries.Single().Nutrition).Details == expected &&
            diary.ReadDay(day).Single().Nutrition.Scale(.5).Details.Corrections == field.Flag, "Transfer and scale");
        var prefs = diary.WithReports(x => x.Read());
        Check(prefs.Saved.Length == 1 && diary.WithReports(x => x.History()).Length == 2, "Record only approved rows");
        var saved = prefs.WithGoal(4, "100", true).WithGoal(19, "15", false).WithGoal(20, "1.4", false);
        diary.WithReports(x => x.Save(saved, prefs));
        diary.WithReports(x => { x.Remember(10, 19); return true; });
        saved = diary.WithReports(x => x.Read());
        try { diary.WithReports(x => x.Save(prefs, prefs)); Check(false, "Stale preferences accepted"); }
        catch (InvalidOperationException) { }
        Check(saved.View == 10 && saved.Measure == 19 && saved.WithoutGoal(4).Goals.Length == 2, "Remember reports and units");
        var offers = diary.SavedOffers(food);
        Check(offers.Length == 1 && diary.SavedOffers(food with { Grams = 126 }).Length == 0 &&
            diary.SavedOffers(food with { Name = "Other" }).Length == 0 &&
            diary.SavedOffers(food with { Nutrition = body with { Carbs = 2 } }).Length == 0 &&
            diary.SavedOffers(diary.ReadDay(day).Single()).Length == 0, "Only exact, uncorrected portions match");
        Check(DiaryStore.WithCorrections(food, offers).Nutrition.Details == expected, "Reapply saved value with correction marker");
        for (int i = 0; i < NutritionField.Food.Count; i++)
        {
            var result = (offers[0] with { Field = i, Amount = 505 }).Apply(file.Entries.Single().Nutrition);
            Check(PortionFix.Values(result)[i] == 505 && (result.Additional.Corrections & (1 << i)) != 0,
                "Remembered field " + i);
        }
        var stats = GoalReview.Week(after.Days, saved.Goals);
        Check(stats[0] is { Met: 1, Complete: 3, Logged: 6, Days: 6 } && stats[1].Complete == 6, "Zero vs missing");
        var blank = GoalReview.On(after.ComparisonDays[0], saved.Goals);
        Check(blank.All(g => g.Success == null && !g.Logged), "Unlogged days are unrated");
        var daily = GoalReview.On(after.Days.Last(), saved.Goals);
        Check(daily[0].Success == false && daily[0].Status.Contains("over limit") && daily[1].Success == false,
            "Daily minimums and maximums");
        var ideas = GoalReview.Ideas(after.Days, day, daily[1]);
        Check(ideas.Length == 2 && ideas[0].Name == "Test soup" && ideas[0].Portion == "125 g" && ideas[0].Day < day &&
            GoalReview.Ideas(after.Days, day, daily[0]).Length == 0 && GoalReview.Ideas(after.Days, day, blank[1]).Length == 0 &&
            GoalReview.Ideas(after.Days, day, daily[1] with { Amount = 15 }).Length == 0, "Ideas require an unmet and complete daily minimum");
        var weeks = after.ComparisonDays.Concat(after.Days).ToArray();
        Check(GoalPeriod.Select(weeks, 0, true).Days.Length == 7 && GoalPeriod.Select(weeks, 1, true).Days.Length == 5,
            "Weeks clipped to report range");
        var summary = ReviewDocument.Monthly(after, saved.Goals);
        Check(summary.Tables.Length == 7 && !summary.Tables.SelectMany(t => t.Rows).SelectMany(r => r).Contains(food.Name),
            "Summary tables exclude individual foods");
        foreach (var source in new[] { DiaryTransferSource.Windows, DiaryTransferSource.Android })
        {
            const string pass = "report-test-only";
            using var encrypted = new MemoryStream();
            saved.Export(encrypted, source, pass);
            encrypted.Position = 0;
            var incoming = ReportPreferences.Import(encrypted, source, pass);
            Check(incoming.Describe() == saved.Describe() && incoming.Saved[0].SameSlot(saved.Saved[0]), "Report settings exchange");
            encrypted.Position = 0;
            try { ReportPreferences.Import(encrypted, source, "not-the-right-pass"); Check(false, "Wrong passphrase accepted"); }
            catch (InvalidDataException) { }
        }
        foreach (var bad in new[] { saved with { Measure = 28 }, saved with { Goals = [saved.Goals[0], saved.Goals[0]] },
            saved with { Saved = [offers[0] with { Before = [] }] }, saved with { View = -1 } })
        {
            try { bad.Validate(); Check(false, "Invalid settings accepted"); }
            catch (InvalidDataException) { }
        }
        using var copy = new MemoryStream();
        diary.ExportBackup(copy, folder, DateTimeOffset.UtcNow);
        copy.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(copy, folder);
        var restored = new DiaryStore(Path.Combine(folder, "recovered.db"));
        restored.RestoreAndroidBackup(prepared, folder, null);
        Check(restored.ReadDay(day).Single().Nutrition.Details == expected, "Restored all five fields and correction");
        Check(prepared.Summary is { NutrientGoals: 3, CorrectionRules: 1, CorrectionEdits: 2 } &&
            restored.WithReports(x => x.Read()).Describe() == saved.Describe() &&
            restored.SavedOffers(food).Length == 1 && restored.WithReports(x => x.History()).Length == 2,
            "Restored preferences, rules and correction history");
        restored.WithReports(x => { x.Forget(x.History()[0]); return true; });
        Check(restored.WithReports(x => x.History()).Length == 1 && restored.ReadDay(day).Single().Nutrition.Details == expected,
            "Removing history does not change food");
        diary.WithCorrections(c => { c.Revert(undo); return true; });
        Check(diary.WithReports(x => x.History()).Length == 0 && diary.SavedOffers(food).Length == 0 &&
            diary.WithReports(x => x.Read()).Goals.Length == 3, "Undo removes only this edit and its remembered rule");
        Console.WriteLine("v0.7.221–230 nutrient targets, complete days, ideas, correction reuse, exchange and restore passed.");
        Check(diary.ReadDay(day).Single().Nutrition == body, "Undo restores unknowns and metadata");
        diary.Save(diary.ReadDay(day.AddDays(-1)).Single() with { Name = "Changed soup" });
        try { diary.WithCorrections(c => c.Apply(preview, [preview.Candidates[0].Id])); Check(false, "Stale update accepted"); }
        catch (InvalidOperationException error) when (error.Message.StartsWith("The diary changed")) { }
        Check(diary.ReadDay(day).Single().Nutrition == body, "Stale preview rolls back even the first row");
        var protein = NutritionField.Food[1];
        var changed = diary.WithCorrections(c => c.Apply(c.Review(current, protein, 0, false), []));
        Check(diary.ReadDay(day).Single().Nutrition.Protein == 0, "Real zero correction in a column");
        diary.Save(diary.ReadDay(day).Single() with { Meal = "Breakfast" });
        try { diary.WithCorrections(c => { c.Revert(changed); return true; }); Check(false, "Stale undo accepted"); }
        catch (InvalidOperationException error) when (error.Message.StartsWith("The diary changed")) { }
        Console.WriteLine("Nutrient corrections, review, undo, reports, transfer and Android restore passed.");
    }

    private static void CheckReportUpgrade(string folder)
    {
        var path = Path.Combine(folder, "old-report.db");
        var stamp = new DateOnly(2026, 12, 15);
        var source = new DiaryStore(path);
        source.Save(new DiaryEntry(0, stamp, "Lunch", "Legacy entry", 80, null, new(80, 1, null, 2)));
        void Alter(string sql)
        {
            SqliteConnection.ClearAllPools();
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        PreparedAndroidBackup Preview()
        {
            using var db = File.OpenRead(path);
            using var archive = new MemoryStream();
            DiaryBackupArchive.WriteAndroid(db, archive, DateTimeOffset.UtcNow);
            archive.Position = 0;
            return DiaryStore.PrepareAndroidBackup(archive, folder);
        }

        Alter("DROP TABLE nutrient_correction_history; DROP TABLE nutrient_report_preferences; PRAGMA user_version=41;");
        using (var older = Preview())
        {
            var restored = new DiaryStore(Path.Combine(folder, "legacy-restore.db"));
            restored.RestoreAndroidBackup(older, folder, null);
            Check(restored.ReadDay(stamp).Single().Name == "Legacy entry" &&
                restored.WithReports(x => x.Read()).Goals.Length == 0, "Restore previous Android format");
        }
        Check(source.ReadDay(stamp).Single().Name == "Legacy entry" && source.WithReports(x => x.History()).Length == 0,
            "Upgrade without changing previous entries");
        Alter("INSERT INTO nutrient_report_preferences VALUES(1, '{}')");
        try { using var invalid = Preview(); Check(false, "Damaged report settings accepted"); }
        catch (InvalidDataException) { }
        Alter("DELETE FROM nutrient_report_preferences; INSERT INTO nutrient_correction_history(id) VALUES(1)");
        try { using var invalid = Preview(); Check(false, "Damaged history accepted"); }
        catch (InvalidDataException) { }
        Console.WriteLine("Previous Android format, report upgrade and damaged backup checks passed.");
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-planned-actual-");
        try
        {
            CheckCorrections(folder.FullName);
            CheckReportUpgrade(folder.FullName);
            CheckMonthlyDiary(Path.Combine(folder.FullName, "nutrition.db"));
            CheckDailyGoals(Path.Combine(folder.FullName, "daily-goals.db"));
            CheckSharedNutrientLimits(Path.Combine(folder.FullName, "shared-limits.db"));
            CheckDailyTargetDetails(Path.Combine(folder.FullName, "target-details.db"));
            CheckAdvisorReview(Path.Combine(folder.FullName, "review.db"));
            string path = Path.Combine(folder.FullName, "diary.db");
            var diary = new DiaryStore(path) { PlanDay = () => new DateOnly(2026, 12, 31) };
            var week = MealPlanWeek.Containing(new(2026, 12, 17));
            var date = week.First;
            var tomorrow = date.AddDays(1);
            PlanComparison Report() => diary.ReadPlanComparison(week);
            var rice = new DiaryEntry(0, date, "Lunch", "Rice", 200, 168878, new(260, 5, 56, .6));
            var egg = new DiaryEntry(0, date, "Breakfast", "Egg", 50, 173424, new(78, 6, .6, 5));
            diary.AppendMealDrafts([rice, egg, egg with { Day = tomorrow }, rice with { Day = date.AddDays(2) }]);
            Check(Report().Averages().All(m => m is { Count: 0, Old: null, New: null }), "No comparisons without logs");
            var draft = diary.ReadMealPlan(date).Draft;
            var breakfast = draft.Where(f => f.Meal == "Breakfast").ToArray();
            diary.FinishPlannedMeal(date, "Breakfast", breakfast, true);
            var partial = Report();
            var month = diary.ReadMonthReport(date);
            Check(month.Metrics[0] is { Pairs: 1, Plan: 338, Actual: 78, LoggedDays: 1 } &&
                month.Days.Single(d => d.Date == date).Saved, "Monthly totals use the saved plan, not the remaining draft");
            var document = ReviewDocument.Monthly(month);
            Check(document.Tables.Length == 4 && document.Tables.All(table =>
                table.Widths.Sum() == 528 && table.Labels.Length == table.Widths.Length &&
                table.Rows.All(row => row.Length == table.Labels.Length)), "All monthly PDF columns fit the report");
            Check(document.Tables[3].Rows[0].Skip(1).Take(3).SequenceEqual(new[] { "Saved", "338", "78" }),
                "Monthly daily detail does not double count drafts");
            Check(partial.Days[0].Saved.SequenceEqual(draft) && partial.Days[0].Actual.Count == 1 &&
                partial.Days[0].Meals().Select(m => m.Status).SequenceEqual(new[] { "As planned", "Not logged" }) &&
                partial.Averages()[0] is { Old: 338, New: 78, Count: 1 }, "First meal freezes the full day without projecting unlogged food");
            Check(diary.TryUndoMealLog(diary.ReadDailyOverview(date, date).Undo!) && Report().Days[0].Saved.SequenceEqual(draft)
                && Report().Days[0].Actual.Count == 0, "Undo the actual meal while retaining the original comparison");
            diary.FinishPlannedMeal(date, "Breakfast", breakfast, true);
            var left = diary.ReadMealPlan(date).Draft.Single();
            diary.Save(left with { Grams = 100, Nutrition = left.Nutrition.Scale(.5) }, EntryDestination.Draft);
            diary.AddPlanToDiary(date, diary.ReadMealPlan(date).Draft);
            diary.Save(egg with { Meal = "Snacks", Nutrition = new(52, null, 13, 0), Name = "Apple" });
            var logged = Report();
            Check(logged.Days[0].Saved.SequenceEqual(draft) && logged.Days[0].Draft.Count == 0 &&
                logged.Days[0].Meals().Select(m => m.Status).SequenceEqual(new[] { "As planned", "Changed", "Extra" }) &&
                logged.Averages()[0] is { Count: 1, Old: 338, New: 260 } && logged.Averages()[1].Count == 0,
                "Preserve the original portions across edits, later logs, incomplete protein and extra foods");
            diary.AppendMealDrafts([rice with { Day = date.AddDays(2) }]);
            Check(!diary.TrySaveComparison(logged) && Report().Days[1].CanSave, "Roll back every day on a stale week");
            Check(diary.TrySaveComparison(Report(), tomorrow) && !diary.TrySaveComparison(logged, tomorrow) &&
                diary.TrySaveComparison(Report()) && !diary.TrySaveComparison(Report()), "Day and week saves never overwrite a comparison");
            diary.Save(egg with { Day = tomorrow, Nutrition = new(0, 0, 0, 0) });
            diary.Save(egg with { Day = date.AddDays(4) });
            var saved = Report();
            Check(diary.ReadMonthReport(date).Metrics[0] is { Pairs: 2, Plan: 208, Actual: 130 },
                "Monthly means include measured zero on both comparable days");
            Check(saved.Averages()[0] is { Count: 2, Old: 208, New: 130 } &&
                saved.Averages()[1] is { Count: 1, Old: 6, New: 0 } && !saved.Days[4].Paired,
                "Real zeros count and dates without a plan or diary stay out of paired averages");
            using var copy = new MemoryStream();
            diary.ExportBackup(copy, folder.FullName, DateTimeOffset.UtcNow);
            copy.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(copy, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.db"));
            restored.RestoreAndroidBackup(prepared, folder.FullName, null);
            var result = restored.ReadPlanComparison(week);
            Check(prepared.Summary.ComparisonDays == 3 && result.Days[0].Saved.SequenceEqual(draft) &&
                result.Averages().SequenceEqual(saved.Averages()) && restored.TryForgetComparison(result, date) &&
                restored.ReadPlanComparison(week).Days[0].Saved.Count == 0 &&
                restored.ReadDay(date).SequenceEqual(diary.ReadDay(date)), "Backup and remove only the comparison copy");
            SqliteConnection.ClearAllPools();
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "DROP TABLE plan_reference_entries; PRAGMA user_version=40;";
                command.ExecuteNonQuery();
            }
            var migrated = Report();
            Check(migrated.Days.All(d => d.Saved.Count == 0) && !migrated.Days[0].Paired &&
                migrated.Days[1].Draft.SequenceEqual(saved.Days[1].Draft) && migrated.Days[0].Actual.SequenceEqual(saved.Days[0].Actual),
                "Upgrade old diaries without inventing historical plans");
            var matching = new MealComparison("Lunch", [rice, rice, egg], [egg, rice, rice]);
            Check(matching.Status == "As planned" && (matching with { Actual = [rice, egg] }).Status == "Changed",
                "Food order does not matter, but duplicates do");
            var future = date.AddDays(5);
            diary.AppendMealDrafts([egg with { Day = future }]);
            var beforeSave = Report();
            Check(diary.TrySaveComparison(beforeSave, future), "Keep a plan before making edits");
            var newer = diary.ReadMealPlan(future).Draft.Single();
            diary.Save(newer with { Grams = 25, Nutrition = newer.Nutrition.Scale(.5) }, EntryDestination.Draft);
            diary.AddPlanToDiary(future, diary.ReadMealPlan(future).Draft);
            Check(Report().Days[5].Compare(saved.Fields)[0] is { Old: 78, New: 39 },
                "Logging an edited day never replaces an explicit saved copy");
            Console.WriteLine("Android plan comparisons passed for per-meal capture, immutable portions, paired days, missing values, save, migration and restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
