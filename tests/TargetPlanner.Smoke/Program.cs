using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // No App.Run, installed updater, real diary or user theme preferences.
        var app = new App();
        app.InitializeComponent();
        app.Resources.MergedDictionaries.Add(AppearancePalette.Create(false, AppearanceSkin.Plum, false));
        var root = Directory.CreateTempSubdirectory("cc-target-planner-");
        var output = args.Length == 1 ? Directory.CreateDirectory(args[0]).FullName : root.FullName;
        try
        {
            var monday = new DateOnly(2027, 1, 4);
            var first = monday.AddDays(1);
            var data = Path.Combine(root.FullName, "diary");
            var zip = Path.Combine(root.FullName, "targets.zip");
            using (var store = new Store(data))
            {
                var db = store.TargetDatabase;
                using var cmd = db.CreateCommand();
                cmd.CommandText = """
                    INSERT OR REPLACE INTO settings VALUES ('calorie_target',2000),('water_target',8),('protein_target',125);
                    INSERT INTO meal_plan_entries(day,meal,name,serving,quantity,calories) VALUES ('2027-01-09','Dinner','Sample dinner','g',150,530);
                    """;
                cmd.ExecuteNonQuery();
                var week = new ScheduledValues(new(2120, 130, 245, 68), 2300);
                var day = new ScheduledValues(new(2350, 145, 275, 75), 2700);
                WindowsTargetCalendar.Save(db, new(monday, true, null, week), null, false, monday.AddDays(-2));
                foreach (int i in new[] { 1, 3, 5 })
                    WindowsTargetCalendar.Save(db, new(monday.AddDays(i), false, null, day), null, false, monday);
                WindowsTargetCalendar.Save(db, new(null, false, "Training day", day), null, false, monday);
                for (int i = -77; i < 7; i++)
                {
                    if (i < 0 && i % 11 == 0) continue;
                    var key = ReportRange.Key(monday.AddDays(i));
                    cmd.CommandText = """
                        INSERT INTO entries(day,meal,name,serving,quantity,calories,protein,carbs,fat)
                        VALUES($day,'Lunch','Sample meal','g',100,$calories,140,225,65);
                        INSERT INTO daily(day,water) VALUES($day,10);
                        """;
                    cmd.Parameters.Clear();
                    cmd.Parameters.AddWithValue("$day", key);
                    cmd.Parameters.AddWithValue("$calories", i < 0 ? 1760 + (-i * 41) % 540 : new[] { 1680, 2180, 1750, 2240, 1950, 1540, 2080 }[i]);
                    cmd.ExecuteNonQuery();
                }
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    UPDATE entries SET sodium=1100+id*4,fiber=19+id%7,cholesterol=60+id%12,
                       satfat=7+id%7,calcium=760,potassium=2580,phosphorus=1140,
                       sugar=48,added_sugars=12,
                       additional_nutrients='{"Iron":12.8,"VitaminD":7.4,"Selenium":51,"TransFat":0,"Zinc":10,"Magnesium":290}';
                    UPDATE entries SET name=CASE id%4 WHEN 0 THEN 'Vegetable curry' WHEN 1 THEN 'Bean and rice bowl'
                        WHEN 2 THEN 'Chicken sandwich' ELSE 'Pasta with tomato sauce' END
                        WHERE name='Sample meal';
                    UPDATE entries SET name='Homemade lentil soup',sodium=NULL
                        WHERE day IN ('2027-01-05','2026-12-15','2026-12-18');
                    UPDATE entries SET name='Spinach and walnut salad',sodium=NULL,cholesterol=NULL
                        WHERE day IN ('2027-01-08','2026-12-17');
                    """;
                cmd.ExecuteNonQuery();
                var snapshot = WindowsTargetCalendar.Snapshot(db, first);
                if (snapshot.Current.Budget != 15530 || snapshot.Current.Planned != 530 ||
                    store.TargetsFor(ReportRange.Key(first)).Goal("water_target", store.Goal) != 10.8)
                    throw new InvalidOperationException("Unexpected weekly figures.");
                var window = new TargetPlannerWindow(null, db, first)
                    { AdvisorProfile = new HealthProfile { HighBloodPressure = true, SodiumBudget = 1400 } };
                var tabs = (TabControl)window.FindName("Sections");
                var duration = (ComboBox)window.FindName("Duration");
                void Render(string name, Window? preview = null)
                {
                    var source = preview ?? window;
                    var content = (FrameworkElement)source.Content;
                    var size = source is TargetPlannerWindow ? new Size(1050, 685) :
                        source is GroceryWindow ? new Size(930, 647) :
                        source is TrainingWindow ? new Size(990, 680) :
                        source is ActivityDiaryReviewWindow ? new Size(820, 490) :
                        source is AdvisorInsightsWindow ? new Size(980, 665) :
                        source is AdvisorReviewWindow ? new Size(945, 632) :
                        source is NutrientDayWindow ? new Size(840, 575) :
                        source is ReportSettingsWindow ? new Size(640, 550) :
                        source is NutrientCorrectionWindow ? new Size(490, 470) :
                        source is NutritionDatesWindow ? new Size(498, 483) : new Size(895, 510);
                    content.Measure(size);
                    content.Arrange(new Rect(size));
                    content.UpdateLayout();
                    var image = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
                    var panel = new DrawingVisual();
                    using (var brush = panel.RenderOpen()) brush.DrawRectangle(source.Background, null, new Rect(size));
                    image.Render(panel);
                    image.Render(content);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var stream = File.Create(Path.Combine(output, name + ".png"));
                    png.Save(stream);
                }
                Render("Calendar");
                foreach (int offset in new[] { -11, -6, -2, 1, 3, 5 })
                    store.AddExercise(ReportRange.Key(monday.AddDays(offset)), offset == 3 ? "Cycling" : "Walking",
                        25 + offset, 120 + offset * 4);
                var end = monday.AddDays(6);
                var training = TrainingWindow.Read(db, end, 7);
                if (training.Current().WorkoutDays.Length != 3 || training.Current().RestDays.Length != 4 ||
                    training.Current("Walking").WorkoutDays.Length != 2 || training.Previous()?.Sessions.Length != 2 ||
                    training.Current().Nutrition()[0].Workout.Count != 3 || training.Current().Energy.Value != 396)
                    throw new Exception("Workout comparison failed.");
                var exercise = new TrainingWindow(null, store, end);
                Render("Training", exercise);
                var shopping = new GroceryWindow(null, store, monday);
                var line = shopping.Sheet.Lines.Single();
                if (line.Amount != 150 || line.Unit != "g" || line.Name != "Sample dinner") throw new Exception("Draft estimate missing.");
                var sizes = new PackageOptions(new(100, 2.20m), new(250, 4.10m));
                if (!GroceryStorage.Save(db, line, sizes) || GroceryStorage.Save(db, line, null))
                    throw new Exception("Package settings did not protect concurrent changes.");
                var priced = new GroceryWindow(null, store, monday);
                if (priced.Sheet.Lines.Single().Purchase?.Cost != 4.10m) throw new Exception("Windows saved price not used.");
                string groceries = Path.Combine(root.FullName, "sample.ccshop.json");
                var sheet = new GrocerySheet(1, monday, monday.AddDays(6), [
                    new("Brown rice", "g", 1100, new(new(500, 2.65m), new(750, 3.70m))),
                    new("Cherry tomatoes", "g", 420, new(new(250, 2.25m))),
                    new("Eggs", "each", 9, new(new(6, 2.70m), new(12, 4.40m))),
                    new("Greek yogurt", "g", 650, new(new(750, 5.80m))),
                    new("Spinach", "g", 220)]);
                File.WriteAllBytes(groceries, sheet.Encode());
                priced.OpenList(groceries);
                if (!priced.Sheet.Lines.SequenceEqual(sheet.Lines) || priced.Sheet.Lines[0].Purchase?.Cost != 6.35m ||
                    new GroceryWindow(null, store, monday).Sheet.Lines.Single().Packs != sizes)
                    throw new Exception("Android price preview changed local settings or package counts.");
                priced.Quantity.Text = "-1";
                if (priced.Save.IsEnabled || priced.Reply.IsEnabled) throw new Exception("Invalid quantity accepted.");
                priced.Quantity.Text = "1250";
                priced.Purchased.IsChecked = true;
                priced.Cost1.Text = 2.99m.ToString("0.00");
                priced.Save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var reply = GroceryChanges.Decode(priced.Changes().Encode());
                if (reply.Edits is not [{ Purchased: true, Before.Amount: 1100m, After.Amount: 1250m, After.Packs.First.Price: 2.99m }]
                    || !priced.Reply.IsEnabled || !GrocerySheet.Decode(File.ReadAllBytes(groceries)).Lines.SequenceEqual(sheet.Lines)
                    || new GroceryWindow(null, store, monday).Sheet.Lines.Single().Packs != sizes)
                    throw new Exception("Return file mutated the source or missed a change.");
                Render("Groceries", priced);
                priced.Revert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (priced.Reply.IsEnabled || priced.Changes().Edits.Length != 0) throw new Exception("Item reset failed.");
                File.WriteAllText(groceries, "{}");
                try { priced.OpenList(groceries); throw new Exception("Invalid grocery file was accepted."); }
                catch (InvalidDataException) { }
                if (!GroceryStorage.Save(db, line with { Packs = sizes }, null)) throw new Exception("Cannot clear sizes.");
                exercise.Month.IsChecked = true;
                exercise.Kind.SelectedItem = "Walking";
                if (exercise.DatesList.Items.Count < 20 || !exercise.Summary.Text.Contains("5 sessions"))
                    throw new Exception("Training period or filter failed.");
                Render("Walking", exercise);
                exercise.Close();
                var motion = new ActivityDiaryReviewWindow(null,
                    [new(null, new(Guid.NewGuid(), end, new("Walking", 30, new(120, "unspecified")))),
                     new(null, new(Guid.NewGuid(), monday, new("Cycling", 45)))], null);
                Render("ActivityReview", motion);
                if (!motion.Impact.Text.Contains("1/2 with energy")) throw new Exception("Activity transfer coverage failed.");
                motion.Close();
                Console.WriteLine("v0.7.251–260 Windows workout report, activity filter and Android transfer summary passed.");
                var compare = WindowsTargetCalendar.MonthReport(db, first, first.AddMonths(1));
                if (compare.Metrics[0].LoggedDays != 10 || compare.Metrics[0].Pairs != 1)
                    throw new InvalidOperationException($"Unexpected monthly totals {compare.Metrics[0]}");
                tabs.SelectedIndex = 3;
                Render("Monthly");
                TargetReport.SaveMonth(compare, Path.Combine(output, "Monthly-nutrition.pdf"));
                var controls = (Panel)window.FindName("ReportTabs");
                var contents = (Panel)window.FindName("MonthlyTables");
                void OpenSection(int index) =>
                    ((Button)controls.Children[index]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                OpenSection(4);
                Render("Nutrients");
                var nutrientTable = contents.Children.OfType<Grid>().Single();
                var sodiumLink = nutrientTable.Children.OfType<Button>().First();
                sodiumLink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render("Missing");
                if (contents.Children.OfType<Border>().Count() != 2 ||
                    compare.GapDays("Sodium", false).First().Gaps.Single().Name != "Homemade lentil soup")
                    throw new InvalidOperationException("Missing food links do not match the stored entries.");

                OpenSection(6);
                Render("Quality");
                if (contents.Children.OfType<Border>().Count() != NutritionField.Food.Count)
                    throw new InvalidOperationException("Food coverage is missing fields.");
                OpenSection(7);
                Render("TopFoods");
                OpenSection(8);
                Render("NutrientTrend");
                if (contents.Children.OfType<Grid>().Single().Children.OfType<Canvas>().Single().Children.OfType<System.Windows.Shapes.Rectangle>().Count() != 8)
                    throw new InvalidOperationException("Only complete days can appear on the sodium chart.");
                var gapSample = compare.GapDays("Sodium", false).First().Gaps.First();
                var correction = new NutrientCorrectionWindow(null, db, gapSample.EntryId, "Sodium");
                Render("Correction", correction);
                ((TextBox)correction.FindName("Amount")).Text = "380";
                void ActionOn(string name) => ((Button)correction.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ActionOn("Save");
                ((CheckBox)correction.FindName("Remember")).IsChecked = true;
                Render("Review", correction);
                ActionOn("Save");
                var corrections = new DiaryCorrections(db, false);
                var current = corrections.Read(gapSample.EntryId);
                if (current.Marker != "User corrected · Sodium" ||
                    WindowsTargetCalendar.MonthReport(db, first, first.AddMonths(1)).GapDays("Sodium", false).Count() != 1)
                    throw new InvalidOperationException("The correction did not refresh sodium.");
                var edit = corrections.Apply(corrections.Review(current, NutritionField.Food.Single(f => f.Name == "Vitamin C"), 12.5, false), []);
                var exported = new AndroidDiaryImport(store.LocalPath).ReadForExport(first, first);
                if (exported.Entries.Single().Nutrition.Additional is not { VitaminC: 12.5, Corrections: > 0 })
                    throw new InvalidOperationException("Windows transfer dropped vitamin C or the correction flag.");
                corrections.Revert(edit);
                ActionOn("Back");
                if (corrections.Read(gapSample.EntryId).Mask != 0 ||
                    WindowsTargetCalendar.MonthReport(db, first, first.AddMonths(1)).GapDays("Sodium", false).Count() != 2)
                    throw new InvalidOperationException("Undo did not restore the original nutrition.");
                correction.Close();
                var reportStore = new ReportStorage(db);
                var options = new ReportSettingsWindow(null, db);
                void SetGoal(string name, string text, bool maximum)
                {
                    var field = NutritionField.Food.Single(f => f.Name == name);
                    ((ComboBox)options.FindName("Field")).SelectedIndex = field.Index - 4;
                    ((ComboBox)options.FindName("Kind")).SelectedIndex = maximum ? 1 : 0;
                    ((TextBox)options.FindName("Amount")).Text = text;
                    ((Button)options.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                SetGoal("Calcium", "900", false);
                SetGoal("Iron", "12", false);
                SetGoal("Sodium", "1300", true);
                SetGoal("Vitamin C", "50", false);
                Render("ReportSettings", options);
                options.Close();
                var personal = reportStore.Read();
                if (!reportStore.ReadGoals().SequenceEqual(personal.Goals))
                    throw new InvalidOperationException("Dashboard targets diverged from the reports.");
                const string goalDate = "2027-01-09";
                var loggedDay = WindowsGoalDay.Create(goalDate, personal.Goals, store.Entries(goalDate));
                var projectedDay = WindowsGoalDay.Create(goalDate, personal.Goals,
                    store.Entries(goalDate).Concat(store.PlannedEntries(goalDate)));
                if (loggedDay.Totals.Single(t => t.Field.Name == "Calcium") is not { Total: 760, Gap: 140 }
                    || projectedDay.Totals.Any(t => t.Met.HasValue || t.Count != 2))
                    throw new InvalidOperationException("A partial plan was rated or a portion counted twice.");
                var trial = store.Entries(goalDate).Single().Nutrition;
                var pair = loggedDay.Compare(trial, trial.Scale(.1)).ToArray();
                if (pair.Length != 4 || !pair[1].Selected.Contains("Goal met") || !pair[1].Alternative.Contains("64 mg to goal")
                    || !loggedDay.Preview(trial).Contains("1520 mg") || !pair[3].Selected.Contains("Incomplete"))
                    throw new InvalidOperationException("Incorrect personal goal preview in Compare foods.");
                var dailyWindow = new NutrientDayWindow(null, store, goalDate);
                Render("NutrientDay", dailyWindow);
                ((RadioButton)dailyWindow.FindName("Projected")).IsChecked = true;
                if (((Panel)dailyWindow.FindName("Goals")).Children.Count != 4 ||
                    ((Panel)dailyWindow.FindName("Meals")).Children.OfType<TextBlock>().All(x => !x.Text.Contains("Planned")))
                    throw new InvalidOperationException("The planned food was not labelled.");
                Render("NutrientPlan", dailyWindow);
                dailyWindow.Close();

                var health = new HealthProfile(Stones: true, SodiumBudget: 1500, CalciumTarget: 900)
                    { Diabetes = true, MealCarbohydrateBudget = 48 };
                var reviewDate = new DateOnly(2027, 1, 9);
                using (var tx = store.TargetDatabase.BeginTransaction(deferred: true))
                {
                    var reviewSnapshot = MonthlyFoodStorage.ReadReview(tx, reviewDate, false, ReviewRule.FromProfile(health), health.MealCarbohydrateBudget);
                    if (reviewSnapshot.Rules.Length != 6 || reviewSnapshot.PlannedCount != 1 ||
                        reviewSnapshot.Rules.Count(r => r.Difference != null) != 2 ||
                        reviewSnapshot.Results(1, false).Single(x => x.Rule.Field.Name == "Calcium") is not
                            { Average: 760, Rule.Source: ReviewSource.Personal | ReviewSource.Advisor } ||
                        reviewSnapshot.Results(1, true).Any(x => !x.Rule.PerMeal && x.Complete != 0))
                        throw new InvalidOperationException("Windows review counts, overlaps, limits or remaining plan changed.");
                }
                AdvisorReviewWindow ReviewWindow() => new(null, store, reviewDate, () => health, _ => { });
                AdvisorInsightsWindow InsightsWindow() => new(null, store, reviewDate, () => health, _ => { });
                using (var tx = db.BeginTransaction(deferred: true))
                {
                    var insights = MonthlyFoodStorage.ReadInsights(tx, reviewDate, 7, false, ReviewRule.FromProfile(health), health.MealCarbohydrateBudget);
                    if (insights.Patterns.Length != 6 || insights.Patterns[0].Rule.Difference == null ||
                        insights.Gaps.Count(f => f.Portions.Any(p => p.Rules.Any(r => r.Field.Name == "Sodium"))) != 2 ||
                        insights.Gaps.Sum(f => f.Portions.Count(p => p.Rules.Any(r => r.Field.Name == "Vitamin C"))) != 7 ||
                        insights.Patterns[0].Current.Complete != 5 ||
                        insights.Outlook.Single().Checks.Any(c => c.After.Balance.Complete) ||
                        insights.Summary().Contains("Homemade") || insights.Summary().Contains("Sample dinner"))
                        throw new InvalidOperationException("Desktop Advisor history, summary, gaps or forecast changed.");
                }
                var insightsWindow = InsightsWindow();
                var optionList = (Panel)insightsWindow.FindName("Items");
                var insightDetails = (Panel)insightsWindow.FindName("Details");
                void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render("Insights", insightsWindow);
                if (optionList.Children.Count != 6 || insightDetails.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single().Children.Count != 7)
                    throw new InvalidOperationException("Missing desktop review checks or weekdays.");
                Click((Button)insightDetails.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single().Children[3]);
                if (!insightDetails.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Any())
                    throw new InvalidOperationException("Date did not open its portions.");
                ((RadioButton)insightsWindow.FindName("Month")).IsChecked = true;
                Click((Button)optionList.Children[2]);
                Render("InsightsMonth", insightsWindow);
                if (insightDetails.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single().Children.Count != 30)
                    throw new InvalidOperationException("Period change did not refresh the selected check.");
                ((RadioButton)insightsWindow.FindName("Gaps")).IsChecked = true;
                Render("InsightsGaps", insightsWindow);
                if (optionList.Children.Count != 6 || !insightDetails.Children.OfType<WrapPanel>().Any())
                    throw new InvalidOperationException("No correction actions in the gap list.");
                Click((Button)insightsWindow.FindName("Preview"));
                Render("InsightsSummary", insightsWindow);
                ((RadioButton)insightsWindow.FindName("Plans")).IsChecked = true;
                var firstCheck = insightDetails.Children.OfType<Expander>().First();
                firstCheck.IsExpanded = true;
                if (optionList.Children.Count != 1 || firstCheck.Content == null || ((Button)insightsWindow.FindName("Preview")).IsEnabled)
                    throw new InvalidOperationException("Projected data appeared in preview or portion details were missing.");
                Render("InsightsPlans", insightsWindow);
                insightsWindow.Close();
                Console.WriteLine("v0.7.271–280 Windows Advisor insights, calendar, corrections, summaries and projections passed.");
                var advisorReview = ReviewWindow();
                Render("AdvisorReview", advisorReview);
                ((RadioButton)advisorReview.FindName("Projected")).IsChecked = true;
                var summary = (Panel)advisorReview.FindName("Details");
                if (!summary.Children.OfType<TextBlock>().Any(x => x.Text.Contains("Planned")))
                    throw new InvalidOperationException("Review did not show planned portions.");
                Render("AdvisorProjected", advisorReview);
                ((RadioButton)advisorReview.FindName("Week")).IsChecked = true;
                var history = summary.Children.OfType<Expander>().First();
                history.IsExpanded = true;
                if (history.Content is not Panel foodList || !foodList.Children.OfType<Button>().Any() ||
                    ((RadioButton)advisorReview.FindName("Projected")).IsChecked == true)
                    throw new InvalidOperationException("History must show food details and exclude the plan.");
                Render("AdvisorWeek", advisorReview);
                ((RadioButton)advisorReview.FindName("Month")).IsChecked = true;
                ((Button)((Panel)advisorReview.FindName("Checks")).Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (((Panel)advisorReview.FindName("Checks")).Children.Count != 6)
                    throw new InvalidOperationException("Switching periods lost a check.");
                advisorReview.Close();
                Console.WriteLine("v0.7.241–250 Windows Nutrition review, Advisor checks, plan and history passed.");
                Console.WriteLine("v0.7.231–240 Windows diary nutrient targets, previews, comparison and projected meals passed.");
                if (personal.Goals.Length != 4 || reportStore.History().Length != 0 || personal.Saved.Length != 0)
                    throw new InvalidOperationException("Saving targets or undoing corrections failed.");
                ((Panel)window.FindName("CalendarCells")).Children.OfType<Button>().First()
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                OpenSection(9);
                Render("DailyGoals");
                if (contents.Children.OfType<Border>().Count() != 4)
                    throw new InvalidOperationException("Daily goals were not refreshed.");
                OpenSection(10);
                for (int step = 0; step < 3; step++)
                    contents.Children.OfType<DockPanel>().Single().Children.OfType<Button>().First()
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render("Consistency");
                OpenSection(11);
                Render("Ideas");
                if (reportStore.Read().View != 11) throw new InvalidOperationException("Last report not remembered.");
                TargetReport.SaveMonth(compare, Path.Combine(output, "Goal-report.pdf"), personal.Goals);
                var remembered = new TargetPlannerWindow(null, db, first);
                ((TabControl)remembered.FindName("Sections")).SelectedIndex = 3;
                if (((Panel)remembered.FindName("MonthlyTables")).Children.OfType<DockPanel>().Count() != 1)
                    throw new InvalidOperationException("Could not reopen the last report.");
                ((Button)remembered.FindName("SevenDays")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (((TextBlock)remembered.FindName("MonthlyHeading")).Text != MonthWindow.Recent(DateOnly.FromDateTime(DateTime.Today), 7).Period)
                    throw new InvalidOperationException("Recent days required manual dates.");
                remembered.Close();
                OpenSection(3);
                Render("Daily");
                if (contents.Children.OfType<Grid>().Single().Children.OfType<Button>().Count() != 10)
                    throw new InvalidOperationException("Diary dates are missing.");
                var range = MonthWindow.Custom(first.AddDays(-6), first, first.AddDays(-27), first.AddDays(-21));
                var picker = new NutritionDatesWindow(null, range);
                Render("CompareDates", picker);
                picker.Close();
                var resume = new TargetPlannerWindow(null, db, first);
                resume.ResumeReport(new(first, range, 4, "Sodium", false, 0));
                if (((TextBlock)resume.FindName("MonthlyHeading")).Text != range.Period ||
                    ((Panel)resume.FindName("MonthlyTables")).Children.OfType<Grid>().Single().RowDefinitions.Count != 21)
                    throw new InvalidOperationException("The date comparison was lost after returning.");
                Render("Custom", resume);
                resume.Close();
                TargetReport.SaveMonth(WindowsTargetCalendar.NutritionReport(db, range), Path.Combine(output, "Custom-nutrition.pdf"));
                var longRange = MonthWindow.Custom(first.AddDays(-365), first, first.AddYears(-3), first.AddYears(-3).AddDays(365));
                if (WindowsTargetCalendar.NutritionReport(db, longRange).Days.Length != 366)
                    throw new InvalidOperationException("A full leap year must fit.");
                Console.WriteLine("v0.7.208–211 interactive dates, nutrient gaps, restored report and annual comparisons passed.");
                tabs.SelectedIndex = 4;
                Render("CopyMove");
                var changes = CalendarEdits.Transfer(db, monday, monday.AddDays(21), 1, true, monday.AddDays(-2));
                var confirmation = new ScheduleConfirmWindow(null, changes);
                Render("ConfirmMove", confirmation);
                confirmation.Close();
                var replacement = new CalendarDifference(new(first, false, null, day with { Water = 2800 }),
                    snapshot.Selected.Day, null);
                var newTemplate = new CalendarDifference(new(null, false, "Rest day", week), null, null);
                var overlap = new CalendarDifference(new(first, true, null, week), null, monday);
                var review = new CalendarReviewWindow(null, [replacement, newTemplate, overlap], null);
                Render("WindowsReview", review);
                if (review.Choices is not [{ UseIncoming: false }, { UseIncoming: true }, { UseIncoming: false }])
                    throw new InvalidOperationException("Unexpected calendar review defaults.");
                review.Close();
                tabs.SelectedIndex = 1;
                Render("Budget");
                var rows = (StackPanel)window.FindName("Results");
                if (rows.Children.Count != 8 || rows.Children.OfType<Button>().Any(row =>
                    row.Content is not Grid grid || grid.ColumnDefinitions.Any(column => column.ActualWidth < 64)))
                    throw new InvalidOperationException("Weekly results do not fit the expected width.");
                tabs.SelectedIndex = 2;
                duration.SelectedIndex = 2;
                Render("Trends");
                #pragma warning disable WPF0001 // Match the app's Fluent theme switch.
                app.ThemeMode = ThemeMode.Dark;
                #pragma warning restore WPF0001
                app.Resources.MergedDictionaries.Add(AppearancePalette.Create(true, AppearanceSkin.Plum, false));
                Render("Dark");
                var darkExercise = new TrainingWindow(null, store, end);
                Render("DarkTraining", darkExercise);
                var darkList = new GroceryWindow(null, store, monday);
                File.WriteAllBytes(groceries, sheet.Encode());
                darkList.OpenList(groceries);
                Render("DarkGroceries", darkList);
                darkExercise.Close();
                tabs.SelectedIndex = 3;
                OpenSection(4);
                Render("DarkMonthly");
                OpenSection(5);
                Render("DarkGaps");
                OpenSection(8);
                Render("DarkNutrientTrend");
                OpenSection(9);
                Render("DarkDailyGoals");
                var darkInsights = InsightsWindow();
                ((RadioButton)darkInsights.FindName("Month")).IsChecked = true;
                Render("DarkInsights", darkInsights);
                darkInsights.Close();
                var darkReview = ReviewWindow();
                ((RadioButton)darkReview.FindName("Month")).IsChecked = true;
                Render("DarkAdvisorReview", darkReview);
                darkReview.Close();
                var darkDay = new NutrientDayWindow(null, store, goalDate);
                Render("DarkNutrientDay", darkDay);
                darkDay.Close();
                tabs.SelectedIndex = 1;
                Render("DarkBudget");
                window.Close();
                TargetReport.Save(snapshot, 0, 12, Path.Combine(output, "Weekly-targets.pdf"));
                if (args.Length == 1)
                {
                    var entries = new AndroidDiaryImport(store.LocalPath).ReadForExport(monday.AddDays(-49), monday.AddDays(-15));
                    using (var diarySample = File.Create(Path.Combine(output, "Report-example.ccdiary")))
                        EncryptedDiaryFile.Write(diarySample, entries, DiaryTransferSource.Windows, "sampledates211");
                    var schedule = new AndroidDiaryImport(store.LocalPath).ReadForExport(monday, monday.AddDays(6),
                        includeDiary: false, includeCalendar: true, includeTemplates: true);
                    using var sample = File.Create(Path.Combine(output, "Schedule.ccdiary"));
                    EncryptedDiaryFile.Write(sample, schedule, DiaryTransferSource.Windows, "sampletarget200");
                }
                var planDay = ReportRange.Key(monday.AddDays(5));
                var pending = store.PlannedEntries(planDay);
                if (pending.Count != 1 || store.LogMealPlan(planDay, pending) != 1)
                    throw new InvalidOperationException("Meal plan did not log once.");
                var loggedReport = WindowsTargetCalendar.MonthReport(db, first, first.AddMonths(1));
                if (loggedReport.Metrics[0] is not { Plan: 530, Actual: 2070, Pairs: 1 } ||
                    !loggedReport.Days.Single(d => d.Date == monday.AddDays(5)).Saved)
                    throw new InvalidOperationException("Saved plan or actual intake changed after logging.");
                var vitamin = NutritionField.Food.Single(f => f.Name == "Vitamin C");
                var toSave = corrections.Read(gapSample.EntryId);
                var original = new AndroidDiaryImport(store.LocalPath).ReadForExport(first, first).Entries.Single();
                corrections.Apply(corrections.Review(toSave, vitamin, 4.75, false), [], remember: true);
                using var prefsStream = new MemoryStream();
                var toExport = reportStore.Read();
                toExport.Export(prefsStream, DiaryTransferSource.Windows, "test-report-file");
                if (args.Length == 1) File.WriteAllBytes(Path.Combine(output, "Report-example.ccreports"), prefsStream.ToArray());
                prefsStream.Position = 0;
                var settings = ReportPreferences.Import(prefsStream, DiaryTransferSource.Windows, "test-report-file");
                if (settings.Goals.Length != 4 || settings.Saved.Single().Amount != 4.75 || settings.View != 9)
                    throw new InvalidOperationException("Report preferences did not survive exchange.");
                using var protectedFile = new MemoryStream();
                var corrected = new AndroidDiaryImport(store.LocalPath).ReadForExport(first, first);
                EncryptedDiaryFile.Write(protectedFile, corrected, DiaryTransferSource.Windows, "test-only-portion");
                protectedFile.Position = 0;
                var received = EncryptedDiaryFile.Read(protectedFile, DiaryTransferSource.Windows, "test-only-portion");
                if (received.Entries.Single().Nutrition.Additional !=
                    corrected.Entries.Single().Nutrition.Additional)
                    throw new InvalidOperationException("Encrypted transfer lost the corrected value.");
                new DiaryBackup(store.LocalPath).Create(zip);
                var offeredDay = first.AddYears(2);
                var originalValues = AndroidDiaryImport.FromTransferNutrition(original.Nutrition) with { Oxalate = 6 };
                var testFood = new Food(1, original.Name, "USDA", "g", 100, originalValues);
                var testPortion = new Serving(original.Serving, 1);
                foreach (var confirm in new[] { true, false })
                {
                    bool offered = false;
                    store.AddEntry(ReportRange.Key(offeredDay), "Lunch", testFood, testPortion, original.Quantity,
                        originalValues, values => { offered = values.Single().Amount == 4.75; return confirm; });
                    var entry = new AndroidDiaryImport(store.LocalPath).ReadForExport(offeredDay, offeredDay).Entries.Single();
                    if (!offered || entry.Nutrition.Additional.VitaminC != (confirm ? 4.75 : original.Nutrition.Additional.VitaminC))
                        throw new InvalidOperationException("Saved corrections must be optional when logging.");
                    offeredDay = offeredDay.AddDays(1);
                }
                // A larger history stresses the bounded queries without changing the exported sample or backup.
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    WITH RECURSIVE n(i) AS (VALUES(1) UNION ALL SELECT i+1 FROM n WHERE i<3650)
                    INSERT INTO entries(day,meal,name,serving,quantity,calories,protein,carbs,fat)
                    SELECT date('2026-10-01','-'||i||' days'),'Lunch','Historical meal','g',100,500,20,70,16 FROM n;
                    """;
                cmd.ExecuteNonQuery();
                var period = MonthWindow.Recent(new DateOnly(2026, 9, 30), 90);
                var longReport = WindowsTargetCalendar.NutritionReport(db, period);
                if (longReport.Metrics[0] is not { LoggedDays: 90, PreviousDays: 90, Logged: 500 })
                    throw new InvalidOperationException("Daily comparison counts changed across the page boundary.");
                if (args.Length == 1)
                    TargetReport.SaveMonth(longReport, Path.Combine(output, "Quarter-nutrition.pdf"));
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 12; i++)
                {
                    var month = WindowsTargetCalendar.Snapshot(db, first.AddMonths(-i));
                    if (month.Weeks.Length != 12 || month.Weeks.Any(w => w.Days.Length != 7))
                        throw new InvalidOperationException("Invalid trend length.");
                }
                Console.WriteLine($"12 monthly snapshots with 10 years of history in {watch.Elapsed.TotalMilliseconds:F0} ms.");
                cmd.CommandText = "UPDATE settings SET value='{' WHERE key='date_targets_2027-01-05'";
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Missing test day.");
                var invalidZip = Path.Combine(root.FullName, "invalid.zip");
                try
                {
                    new DiaryBackup(store.LocalPath).Create(invalidZip);
                    using var unexpected = DiaryBackup.Prepare(invalidZip);
                    throw new InvalidOperationException("Corrupt scheduled targets accepted.");
                }
                catch (InvalidDataException) { }
            }
            var restoredDir = Directory.CreateDirectory(Path.Combine(root.FullName, "restored"));
            using (var prepared = DiaryBackup.Prepare(zip))
                new DiaryBackup(Path.Combine(restoredDir.FullName, "diary.sqlite")).Restore(prepared);
            using var reopened = new Store(restoredDir.FullName);
            var recovered = new ReportStorage(reopened.TargetDatabase);
            if (recovered.Read().Goals.Length != 4 || recovered.Read().Saved.Single().Amount != 4.75 ||
                recovered.History().Single().DiaryDay != ReportRange.Key(first))
                throw new InvalidOperationException("Backup lost report settings or correction history.");
            Console.WriteLine("v0.7.221–230 Windows report settings, daily goals, consistency, ideas, transfer and backup passed.");
            var restored = WindowsTargetCalendar.Snapshot(reopened.TargetDatabase, first);
            if (restored.Templates.Length != 1 || restored.Selected.Effective.Water != 2700 ||
                restored.Current.Budget != 15530) throw new InvalidOperationException("Restored targets changed.");
            if (WindowsTargetCalendar.MonthReport(reopened.TargetDatabase, first, first.AddMonths(1)).Metrics[0]
                is not { Plan: 530, Actual: 2070, Pairs: 1 })
                throw new InvalidOperationException("Saved plan did not survive backup.");
            var roundTrip = new AndroidDiaryImport(reopened.LocalPath).ReadForExport(first, first);
            if (roundTrip.Entries.Single().Nutrition.Additional is not { VitaminC: 4.75, Corrections: > 0 })
                throw new InvalidOperationException("Backup lost the vitamin or correction marker.");
            Console.WriteLine("v0.7.212–220 corrections, undo, coverage, contributors, trends, encrypted transfer and restore passed.");
            CalendarEdits.Undo(reopened.TargetDatabase, monday).Commit(reopened.TargetDatabase, monday);
            if (reopened.TargetsFor(ReportRange.Key(monday.AddDays(5))).Day != null)
                throw new InvalidOperationException("Restored undo did not reverse the last date.");
            Console.WriteLine("WPF calendar, logged plans, undo, weekly and monthly reports, PDF and backup round trip passed.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            root.Delete(true);
        }
    }
}
