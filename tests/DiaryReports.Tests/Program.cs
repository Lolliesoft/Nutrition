using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

if (args is ["--benchmark-food-search"])
{
    MobileFoodCatalogChecks.BenchmarkAsync().GetAwaiter().GetResult();
    return;
}

const string fields = "calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium";
using var connection = new SqliteConnection("Data Source=:memory:");
connection.Open();
using (var seed = connection.CreateCommand())
{
    seed.CommandText = """
        CREATE TABLE entries(day TEXT, meal TEXT, calories REAL, carbs REAL, fat REAL, protein REAL, fiber REAL,
            satfat REAL, cholesterol REAL, sodium REAL, sugar REAL, calcium REAL);
        CREATE TABLE exercises(day TEXT, minutes REAL, calories REAL, energy_method TEXT);
        CREATE TABLE daily(day TEXT PRIMARY KEY, water INTEGER);
        CREATE TABLE checkins(day TEXT PRIMARY KEY, weight REAL, steps INTEGER, note TEXT);
        CREATE TABLE settings(key TEXT PRIMARY KEY, value REAL);

        INSERT INTO entries VALUES
            ('2026-11-17','Lunch',1200,120,50,60,12,5,33,400,7,150),
            ('2026-11-24','Breakfast',400,80,10,30,8,2,10,250,8,100),
            ('2026-11-24','Snacks',600,20,20,20,1,3,20,150,8,150),
            ('2026-11-26','Lunch',300,60,10,30,3,4,15,200,9,200),
            ('2026-11-26','Lunch',NULL,4,NULL,3,0,NULL,0,NULL,0,0),
            ('2026-11-28','Lunch',0,0,0,0,0,0,0,0,0,0),
            ('2026-11-30','Lunch',350,50,5,10,2,1,8,400,3,100),
            ('2026-12-01','Lunch',999,50,5,10,2,1,8,400,3,100);

        INSERT INTO exercises VALUES
            ('2026-11-24',30,100,'manual-active'),('2026-11-24',10,50,'unspecified'),
            ('2026-11-26',10,0,'device-active'),('2026-11-28',15,20,'unspecified');
        INSERT INTO daily VALUES ('2026-11-24',6),('2026-11-26',0);
        INSERT INTO checkins VALUES
            ('2026-11-17',182,800,''),('2026-11-24',180,3200,''),('2026-11-26',178,0,''),
            ('2026-11-27',NULL,NULL,'Journal only'),('2026-11-30',175,5000,'');
        INSERT INTO settings VALUES ('calorie_target',2000),('fiber_target',28),('water_target',6),('exercise_target',30);
        """;
    seed.ExecuteNonQuery();
}

static void Equal<T>(T expected, T actual, string context)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{context}. Expected {expected}, got {actual}.");
}

var end = new DateOnly(2026, 11, 30);
var week = ReportRange.EndingOn(end, 7);
var prior = week.Previous()!.Value;
Equal(new DateOnly(2026, 11, 24), week.Start, "Inclusive start");
Equal(new DateOnly(2026, 11, 17), prior.Start, "Equal prior period");
Equal(week.Start.AddDays(-1), prior.End, "No overlapping dates");
Equal(new DateOnly(2026, 10, 31), ReportRange.EndingOnMonths(end, 1).Start, "Calendar month preset");
Equal(DateOnly.MinValue, ReportRange.EndingOnMonths(DateOnly.MinValue, 12).Start, "Earliest year preset");
Equal<ReportRange?>(null, ReportRange.EndingOn(DateOnly.MinValue, 7).Previous(), "Prior period at earliest date");

var diary = DiaryReport.Read(connection, new(prior.Start, end), fields);
var firstDay = diary.Day(week.Start)!;
Equal(1000d, firstDay.Nutrition?.Calories, "Total across meals");
Equal(850d, firstDay.NetCalories, "Net logged includes all exercise");
Equal(100d, firstDay.ActiveCalories, "Active exercise excludes legacy basis");
Equal(50d, firstDay.OtherExerciseCalories, "Unknown-basis exercise stacked separately");
Equal<ReportDay?>(null, diary.Day(week.DateAt(1)), "Unlogged day absent");
Equal<ReportDay?>(null, diary.Day(week.DateAt(3)), "Journal-only check-in excluded");
Equal<double?>(null, diary.Day(week.DateAt(2))?.Nutrition?.Calories, "Unknown nutrient propagates within a meal");
Equal(64d, diary.Day(week.DateAt(2))?.Nutrition?.Carbs, "Known nutrient on same day retained");
Equal<double?>(null, diary.Day(week.DateAt(2))?.NetCalories, "Unknown food Calories leave net unknown");
Equal(0d, diary.Day(week.DateAt(2))?.Steps, "Explicit zero steps");
Equal(0d, diary.Day(week.DateAt(2))?.Water, "Explicit zero cups");
Equal(0d, diary.Day(week.DateAt(2))?.ActiveCalories, "Explicit zero active energy");
Equal(-20d, diary.Day(week.DateAt(4))?.NetCalories, "Negative net logged with explicit zero food Calories");
Equal<ReportDay?>(null, diary.Day(end.AddDays(1)), "Range query excludes later logs");

ReportViewData Build(ReportView view, bool compare = false, int nutrient = 0, bool exerciseCalories = false) =>
    new ReportViews(diary, week, compare ? prior : null).Build(view, ["Breakfast", "Lunch", "Dinner"],
        ReportViews.Nutrients[nutrient], exerciseCalories);

var overview = Build(ReportView.Overview, compare: true);
var rows = overview.Table().Rows;
Equal(7, rows.Length, "One table row per day");
Equal<object?>(null, rows[1][1], "Missing values remain blank in table");
Equal<object?>(0d, rows[4][1], "Recorded zero appears in table");
Equal<object?>(2000d, rows[1][3], "Current target series");
Equal<object?>(prior.Start, rows[0][4], "Previous period offset labels real dates");
Equal<object?>(1200d, rows[0][5], "Previous period value aligned");
Equal("450 Cal", overview.Cards[0].Value, "Average uses days with known Calories, including zero");

var macro = Build(ReportView.Breakdown);
Equal(1, macro.Macros![0].Breakdown.RecordedDays, "Ending day macro chart");
Equal(3, macro.Macros[1].Breakdown.RecordedDays, "Complete days in seven-day macro chart");
Equal(285d, macro.Macros[0].Breakdown.Calories, "Macro kcal derived from grams");
var comparison = Build(ReportView.Breakdown, compare: true);
Equal(prior, comparison.Macros![1].Range, "Macro comparison uses matching prior period");
var unknownMacro = MacroBreakdown.Calculate([diary.Day(week.DateAt(2))!]);
Equal(0, unknownMacro.RecordedDays, "Incomplete macros excluded");

var summary = new ReportViews(diary, new(week.Start, week.Start), null)
    .Build(ReportView.DailySummary, ["Breakfast", "Lunch"], ReportViews.Nutrients[0], false).Table();
Equal(12, summary.Headers.Length, "All ten nutrients and meal/count columns");
Equal<object?>("Snacks", summary.Rows[2][0], "Legacy meal included");
Equal<object?>(1000d, summary.Rows[0][2], "Daily totals match overview");
Equal(28d, Build(ReportView.Nutrients, nutrient: 4).Trend!.Series[1].Level, "Applicable nutrient target available");
Equal(4, Build(ReportView.Exercise, compare: true, exerciseCalories: true).Trend!.Series.Length, "Stacked exercise series and comparison");
Equal(40d, Build(ReportView.Exercise).Trend!.Series[0].ValueAt(0), "Exercise duration combined");
Equal(0d, Build(ReportView.Steps).Trend!.Series[0].ValueAt(2), "Zero step bar");
Equal(0d, Build(ReportView.Water).Trend!.Series[0].ValueAt(2), "Zero water bar");

var trend = ReportViews.MovingAverage(new Dictionary<int, double> { [7] = 175, [1] = 177, [0] = 180 });
Equal(176d, trend[7], "Moving average excludes recordings seven days earlier");
Equal(false, trend.ContainsKey(2), "Moving average does not create an unrecorded weigh-in");
Equal(3, Build(ReportView.Weight).Trend!.Series[0].Points.Count, "All weigh-ins in current period");

Console.WriteLine("Diary report range, totals, null/zero, history, and comparison checks passed.");

var defaultLayout = DiaryLayout.Default;
Equal(true, defaultLayout.Columns.Single(column => column.Key == "fiber").Visible, "Fibre appears by default");
Equal(14, defaultLayout.Columns.Count, "All tracked nutrients can be displayed");
Equal(false, defaultLayout.Columns.Single(column => column.Key == "potassium").Visible, "Potassium is an optional diary column");
Equal(false, defaultLayout.Columns.Single(column => column.Key == "phosphorus").Visible, "Phosphorus is an optional diary column");
Equal("0", DiaryNutrient.Format(0), "Recorded zero is displayed");
Equal("—", DiaryNutrient.Format(null), "Unrecorded values are displayed as dashes");
Equal(4, DiaryNutrient.All.Single(nutrient => nutrient.Key == "fiber").Index, "Fibre uses the stored fibre value");
var updatedNutrition = new Nutrients(100, 18, 2, 2, 1, 0, 0, 40, 4, 4)
{ AddedSugars = 0, Oxalate = 12, Potassium = 120, Phosphorus = 0 };
Equal<double?>(0, updatedNutrition.DiaryValues()[DiaryNutrient.All.Single(nutrient => nutrient.Key == "added-sugars").Index], "Added sugar column can show a known zero");
Equal<double?>(12, updatedNutrition.DiaryValues()[DiaryNutrient.All.Single(nutrient => nutrient.Key == "oxalate").Index], "Oxalate column uses the stored estimate");
Equal<double?>(null, Nutrients.Sum([updatedNutrition, updatedNutrition with { Oxalate = null }]).Oxalate, "An incomplete estimate is unknown in diary totals");
Equal<double?>(120, updatedNutrition.DiaryValues()[DiaryNutrient.All.Single(nutrient => nutrient.Key == "potassium").Index], "Potassium column uses the recorded amount");
Equal<double?>(0, Nutrients.Sum([updatedNutrition, updatedNutrition]).Phosphorus, "A known zero remains zero in diary totals");
Equal<double?>(null, Nutrients.Sum([updatedNutrition, updatedNutrition with { Potassium = null }]).Potassium, "A missing mineral makes the diary total unknown");

DiaryEntry Food(long id, string meal, double? fibre) =>
    new(id, ReportRange.Key(end), meal, $"Food {id}", "1 serving", 1, new(50, 1, 2, 3, fibre, 0, 0, 0, 0, 0));

DiaryEntry[] mixedFibreDay =
[
    Food(101, "Breakfast", 2.03), Food(102, "Morning snack", 0), Food(103, "Afternoon snack", null),
    Food(104, "Afternoon snack", 1.01), Food(105, "Dinner", null), Food(106, "Evening snack", 1)
];
var fibreDay = DiaryFibreTotal.From(mixedFibreDay);
Equal("4.04*", fibreDay.Display, "Daily fibre adds recorded values from every meal");
Equal("Partial fibre subtotal from 4 of 6 foods.", fibreDay.CoverageNote, "The daily subtotal includes coverage and counts a recorded zero");
var fibreSections = DiaryMeals.Group(mixedFibreDay, SnackLayout.BetweenMeals);
Equal("1.01*", fibreSections.Single(section => section.Name == "Afternoon snack").Fibre.Display, "A missing drink value does not hide the snack's recorded fibre");
Equal("—", fibreSections.Single(section => section.Name == "Dinner").Fibre.Display, "A meal with only missing fibre values stays unavailable");
Equal("0", fibreSections.Single(section => section.Name == "Morning snack").Fibre.Display, "An explicit zero is shown without a partial marker");
Equal("2.01*", DiaryMeals.Group(mixedFibreDay, SnackLayout.Together).Single(section => section.Combined).Fibre.Display,
    "Combined snacks add their recorded fibre across meal groups");
Equal("0*", DiaryFibreTotal.From([Food(107, "Lunch", 0), Food(108, "Lunch", null)]).Display, "A subtotal of zero remains partial when another food is missing fibre");
Equal<double?>(null, Nutrients.Sum(mixedFibreDay.Select(entry => entry.Nutrition)).Fiber, "Existing consumers still receive an unknown full total when coverage is incomplete");

var carbBudget = DailyTargetReading.Create(90, 120, minimum: false);
Equal("75%", carbBudget.PercentLabel, "The donut displays the percentage of the budget used");
Equal("30 g left", carbBudget.StatusLabel("g"), "Budget progress keeps the remaining amount and unit");
var fatOver = DailyTargetReading.Create(66, 60, minimum: false);
Equal(DailyTargetStatus.Over, fatOver.Status, "Spending more than a budget is an overage");
Equal("110%", fatOver.PercentLabel, "The centre keeps the real over-budget percentage");
Equal(1d, fatOver.Fraction, "The arc stops at one full turn");
Equal("6 g over", fatOver.StatusLabel("g"), "The amount over budget includes its unit");
Equal("Fat. 66 grams recorded. Budget of 60 grams. 110 percent. 6 grams over budget.",
    fatOver.AccessibleText("Fat", "g"), "Assistive technology receives percentage and amount together");
Equal(DailyTargetStatus.AtLimit, DailyTargetReading.Create(60, 60, minimum: false).Status, "Exactly at a budget is a separate state");
var exerciseMinimum = DailyTargetReading.Create(36, 30, minimum: true);
Equal(DailyTargetStatus.Met, exerciseMinimum.Status, "Exceeding a minimum is a met goal");
Equal("6 min above", exerciseMinimum.StatusLabel("min"), "Minimums report additional minutes without a budget warning");
Equal("1 cup left", DailyTargetReading.Create(7, 8, minimum: true).StatusLabel("cups"), "Water uses the singular unit");
Equal("Goal met", DailyTargetReading.Create(8, 8, minimum: true).StatusLabel("cups"), "Water shows an exact minimum");
var partialFibre = DailyTargetReading.Create(18, 30, minimum: true, coverage: fibreDay.CoverageNote);
Equal("≥60%", partialFibre.PercentLabel, "Recorded fibre coverage is a lower bound");
Equal("≥60%", DailyTargetReading.Create(18.02, 30, minimum: true, coverage: fibreDay.CoverageNote).PercentLabel,
    "A lower bound rounds down so it cannot overstate recorded fibre");
Equal("Partial total", partialFibre.StatusLabel("g"), "A missing fibre value prevents an exact remaining amount");
Equal(DailyTargetStatus.Partial, DailyTargetReading.Create(0, 30, minimum: true, coverage: fibreDay.CoverageNote).Status,
    "A recorded zero can be partial");
Equal("—", DailyTargetReading.Create(null, 90, minimum: false).PercentLabel, "Missing values never look like zero progress");
Equal("0%", DailyTargetReading.Create(0, 90, minimum: false).PercentLabel, "A recorded zero has a valid percentage");
Equal("No target", DailyTargetReading.Create(75, 0, minimum: false).StatusLabel("g"), "An old zero setting leaves the donut unconfigured");

DiaryEntry[] food =
[
    Food(1, "Breakfast", 0), Food(2, "Morning snack", 3.5), Food(3, "Afternoon snack", null),
    Food(4, "Evening snack", 1), Food(5, "Snacks", 0), Food(6, "Imported meal", 0)
];

foreach (var (mode, expected) in new (SnackLayout, string)[]
{
    (SnackLayout.BetweenMeals, "Breakfast,Morning snack,Lunch,Afternoon snack,Dinner,Evening snack,Snacks,Imported meal"),
    (SnackLayout.Together, "Breakfast,Lunch,Dinner,Snacks,Imported meal"),
    (SnackLayout.AfterMeals, "Breakfast,Lunch,Dinner,Morning snack,Afternoon snack,Evening snack,Snacks,Imported meal")
})
{
    var groups = DiaryMeals.Group(food, mode);
    Equal(expected, string.Join(",", groups.Select(group => group.Name)), $"{mode} section order");
    Equal("1,2,3,4,5,6", string.Join(",", groups.SelectMany(group => group.Entries).Select(entry => entry.Id).Order()),
        $"{mode} keeps each entry");
    Equal(300d, Nutrients.Sum(groups.SelectMany(group => group.Entries).Select(entry => entry.Nutrition)).Calories,
        $"{mode} preserves daily totals");
    Equal(0d, groups[0].Total?.Fiber, $"{mode} preserves an explicit zero subtotal");
    var snacks = groups.Single(group => group.Name == "Snacks");
    Equal(mode == SnackLayout.Together ? 4 : 1, snacks.Entries.Count, $"{mode} groups untimed snacks");
    Equal<double?>(mode == SnackLayout.Together ? null : 0, snacks.Total?.Fiber, $"{mode} preserves unknown subtotals");
    Equal("Snacks", snacks.Entries[^1].Meal, $"{mode} keeps the original legacy label");
}

var preferenceDir = Directory.CreateTempSubdirectory("caloriecontext-layout-");
try
{
    var diaryPath = Path.Combine(preferenceDir.FullName, "diary.sqlite");
    Equal(defaultLayout, DiaryLayout.Load(diaryPath), "Older profiles use defaults");
    var customized = new DiaryLayout(
        [new("fiber", true, 97), new("protein", false, 77), new("fiber", false), new("future", true)],
        SnackLayout.AfterMeals, 265);
    customized.Save(diaryPath);
    var loaded = DiaryLayout.Load(diaryPath);
    Equal(new DiaryColumnPreference("fiber", true, 97), loaded.Columns[0], "Column visibility, order, and width persist");
    Equal(new DiaryColumnPreference("protein", false, 77), loaded.Columns[1], "Hidden column width persists");
    Equal(14, loaded.Columns.Count, "Duplicate and unknown keys are dropped and missing preferences filled");
    Equal(SnackLayout.AfterMeals, loaded.Snacks, "Snack layout persists");
    Equal(265d, loaded.FoodWidth, "Pinned food width persists");
    var fitted = loaded.FitColumns();
    Equal(true, fitted.Columns.All(column => column.Width is null), "Auto-fit resets manual nutrient widths");
    Equal<double?>(null, fitted.FoodWidth, "Auto-fit resets the food width");
    Equal(loaded.Snacks, fitted.Snacks, "Auto-fit preserves the snack layout");

    var noNutrients = loaded with { Columns = loaded.Columns.Select(column => column with { Visible = false }).ToArray() };
    noNutrients.Save(diaryPath);
    Equal(false, DiaryLayout.Load(diaryPath).Columns.Any(column => column.Visible), "A food-only layout persists");
    File.WriteAllText(Path.Combine(preferenceDir.FullName, "diary-layout.json"), "{");
    Equal(defaultLayout, DiaryLayout.Load(diaryPath), "Unreadable preferences use defaults");
}
finally { preferenceDir.Delete(recursive: true); }

Console.WriteLine("Diary layout persistence, fibre, snack grouping, and totals checks passed.");

Equal(0, HealthDashboard.Conditions(new(), null, null).Length, "Health trends require opt-in");
var tracked = HealthDashboard.Conditions(new HealthProfile(Stones: true, Digestive: true, SodiumBudget: 1000, CalciumTarget: 900)
{
    HighBloodPressure = true
}, waterGoal: 6, fiberGoal: 25);
Equal("Kidney stones,High blood pressure,Digestive tolerance", string.Join(',', tracked.Select(condition => condition.Label)),
    "Only selected conditions are available on the dashboard");
var healthSodium = tracked[0].Metrics.Single(metric => metric.Label == "Sodium");
var oxalateMetric = tracked[0].Metrics.Single(metric => metric.Label == "Estimated oxalate");
var waterMetric = tracked[0].Metrics.Single(metric => metric.Label == "Water");
var problemMetric = tracked[2].Metrics.Single(metric => metric.Label == "Problem Foods");
var blankNutrition = new Nutrients(null, null, null, null, null, null, null, null, null, null);
var partialHealth = new HealthDiaryDay { Water = 0 };
partialHealth.Foods.Add(new(blankNutrition with { Sodium = 2000, Oxalate = 82.4 }, Linked: true, Marked: true));
partialHealth.Foods.Add(new(blankNutrition, Linked: false, Marked: false));
var completeHealth = new HealthDiaryDay();
completeHealth.Foods.Add(new(blankNutrition with { Sodium = 1000, Oxalate = 0 }, Linked: true, Marked: false));
var overBudget = new HealthDiaryDay();
overBudget.Foods.Add(new(blankNutrition with { Sodium = 1001 }, Linked: true, Marked: false));
Equal(HealthDayStatus.Partial, healthSodium.Status(healthSodium.Measure(partialHealth)), "Partial nutrient data retains a subtotal and coverage");
Equal(HealthDayStatus.WithinBudget, healthSodium.Status(healthSodium.Measure(completeHealth)), "A value at the budget is within target");
Equal(HealthDayStatus.WithinBudget, (healthSodium with { Goal = 0.3 }).Status(new(0.1 + 0.2, 1, 1)), "The exact target is stable under decimal rounding");
Equal(HealthDayStatus.OverBudget, healthSodium.Status(healthSodium.Measure(overBudget)), "Complete totals compare with today's personal budget");
Equal(HealthDayStatus.BelowMinimum, waterMetric.Status(waterMetric.Measure(partialHealth)), "An explicit zero water log is below the minimum");
Equal(HealthDayStatus.Unlogged, waterMetric.Status(waterMetric.Measure(completeHealth)), "An absent water log stays unknown");
Equal(new HealthDayValue(1, 1, 2), problemMetric.Measure(partialHealth), "Only linked entries can be compared with current marks");
Equal(new HealthDayValue(0, 1, 1), problemMetric.Measure(completeHealth), "A linked day with no problem foods has a known zero count");
Equal(new HealthDayValue(82.4, 1, 2), oxalateMetric.Measure(partialHealth), "An oxalate subtotal reflects only stored estimates");
var healthRange = ReportRange.EndingOn(new(2026, 11, 30), 4);
var healthTrend = HealthDashboard.Trend(oxalateMetric, healthRange,
    [oxalateMetric.Measure(null), oxalateMetric.Measure(partialHealth), oxalateMetric.Measure(overBudget), oxalateMetric.Measure(completeHealth)]);
Equal(0d, healthTrend.Series[0].Points[3], "A recorded zero is plotted");
Equal(1, healthTrend.Series[0].Points.Count, "Missing estimates and unlogged days leave gaps");
Equal(PlotStyle.Points, healthTrend.Series[1].Style, "Partial subtotals appear as individual points");
Equal(82.4, healthTrend.Series[1].Points[1], "The partial point retains the subtotal");
var sodiumTrend = HealthDashboard.Trend(healthSodium, healthRange,
    [healthSodium.Measure(null), healthSodium.Measure(partialHealth), healthSodium.Measure(overBudget), healthSodium.Measure(completeHealth)]);
Equal(1000d, sodiumTrend.Series[^1].Level, "The budget guide uses the configured target");
var expandedConditions = HealthDashboard.Conditions(new HealthProfile
{
    ChronicKidneyDisease = true, KidneyPotassiumBudget = 950, KidneyPhosphorusBudget = 750,
    Hyperlipidemia = true, Ibs = true, Ibd = true
}, null, null);
Equal(4, expandedConditions.Length, "The dashboard includes newly selected clinical and digestive conditions");
var ckd = expandedConditions.Single(condition => condition.Label == "Chronic kidney disease (CKD)");
var potassiumMetric = ckd.Metrics.Single(metric => metric.Label == "Potassium");
var phosphorusMetric = ckd.Metrics.Single(metric => metric.Label == "Phosphorus");
var mixedMinerals = new HealthDiaryDay();
mixedMinerals.Foods.Add(new(blankNutrition with { Potassium = 1100, Phosphorus = 0 }, true, false));
mixedMinerals.Foods.Add(new(blankNutrition with { Phosphorus = 175 }, true, false));
Equal(new HealthDayValue(1100, 1, 2), potassiumMetric.Measure(mixedMinerals), "CKD retains the mineral subtotal and coverage");
Equal(HealthDayStatus.Partial, potassiumMetric.Status(potassiumMetric.Measure(mixedMinerals)), "A partial subtotal receives a coverage status");
Equal(HealthDayStatus.WithinBudget, phosphorusMetric.Status(phosphorusMetric.Measure(mixedMinerals)), "A reported zero contributes to complete mineral coverage");
Console.WriteLine("Health dashboard opt-in, daily coverage, problem-food identity, and target trend checks passed.");
ScheduleChecks.Run();
LabReferenceChecks.Run();
await CalendarSyncChecks.RunAsync();
DiaryBackupChecks.Run();
AndroidDiaryTransferChecks.Run();
AndroidDiaryTransferChecks.RunCompatibility();
MobileBackupImportChecks.Run();
MobileNutritionFactsChecks.Run();
MobileNutritionLabelChecks.Run();
MobileFoodCatalogChecks.Run();
MobilePhotoSearchChecks.Run();
MobileTargetScheduleChecks.Run();
MobileTargetReviewChecks.Run();
MobilePersonalDiaryChecks.Run();
MobileRepeatAndHealthChecks.Run();
await MobileConnectedOverviewChecks.RunAsync();
MobileNutrientChecks.Run();
MobileCarePlanChecks.Run();
MobileRecentFoodsChecks.Run();
MobileProfileChecks.Run();
MobilePlanChecks.Run();
MobileAdjustmentChecks.Run();
MobileCelebrationChecks.Run();
await MobileNextChecks.RunAsync();
await MobileRecipeImportChecks.RunAsync();
MobileRecipeBookChecks.Run();
MobileSmartPlanChecks.Run();
MobileWeekCatalogChecks.Run();
MobileLabelScanChecks.Run();
MobileMealBuilderChecks.Run();
MobileFoodSwapChecks.Run();
MobileRecipeSwapChecks.Run();
MobileMealSwapChecks.Run();
MobileWeekReviewChecks.Run();
MobilePortionAdjustmentChecks.Run();
MobileDailyBalanceChecks.Run();
MobilePlanComparisonChecks.Run();
MobilePlannerChecks.Run();
MobileAdvisorInsightChecks.Run();
MobileTrainingChecks.Run();
MobileVisitReportChecks.Run();
MobileNutritionQualityChecks.Run();
MobilePersonalInsightChecks.Run();
MobileBiometricChecks.Run();
await MobileHealthConnectChecks.RunAsync();
MobileGuideChecks.Run();
MobilePremiumChecks.Run();
MobileAccessReminderChecks.Run();
MobileFastingAccessChecks.Run();
MobileActivityCaloriesChecks.Run();
MobileActivityLibraryChecks.Run();
MobileActivityStorageChecks.Run();
MobileWorkoutEnergyChecks.Run();
MobileDiaryChecks.Run();
MobileSavedMealChecks.Run();
MobileProductChecks.Run();
await MobileOpenFoodFactsChecks.RunAsync();
await MobileUsdaBrandedChecks.RunAsync();
await MobileOfflineLookupChecks.RunAsync();
MobileTrendChecks.Run();
await MobileMealPlanChecks.RunAsync();
MobileCheckInChecks.Run();
MobileMedicationPackageChecks.Run();
MobileMedicationLookupChecks.Run();
MobileDailyOverviewChecks.Run();
MobileBackupExportChecks.Run();
MobileBackupRestoreChecks.Run();
MobileProtectedBackupChecks.Run();
MobileDiaryMaintenanceChecks.Run();
MobileIterationChecks.Run();
MobileRecipeChecks.Run();
MobileCopyDayChecks.Run();
MobileJournalChecks.Run();
MobileMedicationCodeChecks.Run();
MobileHealthScheduleChecks.Run();
MobileHealthRecordChecks.Run();
