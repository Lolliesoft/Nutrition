using System.Globalization;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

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
Equal(10, defaultLayout.Columns.Count, "All tracked nutrients can be displayed");
Equal("0", DiaryNutrient.Format(0), "Recorded zero is displayed");
Equal("—", DiaryNutrient.Format(null), "Unrecorded values are displayed as dashes");
Equal(4, DiaryNutrient.All.Single(nutrient => nutrient.Key == "fiber").Index, "Fibre uses the stored fibre value");

DiaryEntry Food(long id, string meal, double? fibre) =>
    new(id, ReportRange.Key(end), meal, $"Food {id}", "1 serving", 1, new(50, 1, 2, 3, fibre, 0, 0, 0, 0, 0));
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

var preferenceDir = Directory.CreateTempSubdirectory("caloriesoft-layout-");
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
    Equal(10, loaded.Columns.Count, "Duplicate and unknown keys are dropped and missing preferences filled");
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
