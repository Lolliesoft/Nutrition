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
