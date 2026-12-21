using System.Text.Json;
using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileWeeklyProgressChecks
{
    private static readonly DateOnly End = new(2027, 1, 3);
    private static DateOnly Day(int offset) => End.AddDays(offset);
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Weekly progress · " + reason);
    }

    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("cc-weekly-progress-");
        try
        {
            Storage(directory.FullName);
            Performance();
            LayoutAndSchedule();
            Console.WriteLine("Android v0.7.166–170 passed for workout schedules, records, four-week calendar, shortcuts, recap, reminder timing and restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }

    private static void Storage(string root)
    {
        var path = Path.Combine(root, "source.sqlite");
        var today = Day(-30);
        var db = new DiaryStore(path) { PlanDay = () => today };
        db.SaveTargetEdits(default, new(2000, 80, 210, 70));
        db.SaveWaterGoal(2000);
        void Put(string key, string value)
        {
            using var connection = new SqliteConnection($"Data Source={path}");
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO settings(key,value) VALUES($key,$json);";
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$json", value);
            cmd.ExecuteNonQuery();
        }
        Put("connected_activity_goals", """{"Steps":7000,"Weekly":{"Minutes":100,"Sessions":2,"RunningKm":5}}""");
        var old = db.ReadActivityHistory();
        var before = old.On(today);
        Check(before.Weekly == new WeeklyWorkoutGoals(100, 2, 5) && old.Workouts.Length == 0, "legacy goals");
        today = End;
        db.SaveActivityGoals(before with { Steps = 8000 }, Day(-12), old);
        db.SaveActivityGoals(before with { Steps = 9000 }, Day(-4));
        var week = new WeeklyWorkoutGoals(150, 3, 8);
        db.SaveActivityGoals(db.ReadActivityGoals(Day(-10)) with { Weekly = week }, Day(-10));
        db.SaveActivityGoals(db.ReadActivityGoals(Day(-10)) with { Weekly = week with { Sessions = 4 } }, Day(-10));
        Check(db.ReadActivityGoals(Day(-11)).Weekly == before.Weekly && db.ReadActivityGoals(Day(-5)).Steps == 8000 &&
            db.ReadActivityGoals().Steps == 9000 && db.ReadActivityGoals().Weekly?.Sessions == 4 &&
            db.ReadActivityHistory().Workouts.Length == 1, "independent timelines and replacement");
        var prior = db.ReadActivityHistory();
        db.SaveActivityGoals(prior.On(End) with { Weekly = null }, End, prior);
        Check(db.ReadActivityGoals().Weekly == null && db.ReadActivityGoals(Day(-7)).Weekly?.Sessions == 4,
            "explicit clear and week end");
        try { db.SaveActivityGoals(before, End, prior); throw new Exception("Stale workout edit accepted."); }
        catch (InvalidOperationException) { }
        db.SaveActivityGoals(db.ReadActivityGoals() with { Weekly = week }, Day(7));
        db.SaveActivityGoals(db.ReadActivityGoals(Day(7)) with { Weekly = week with { RunningKm = 10 }, Steps = 11000 }, Day(14));
        var recorded = db.ReadActivityHistory();
        Check(recorded.Dates.Count() == 6 && recorded.On(Day(6)).Weekly == null &&
            recorded.On(Day(7)).Weekly == week, "future activation and merged dates");

        db.SaveActivity(new ActivityCheckIn(0, Day(-7), "Walking", 25));
        db.SaveActivity(new ActivityCheckIn(0, End, "Yoga", 30));
        db.SaveActivity(new ActivityCheckIn(0, End, "Hockey", 50));
        db.SaveWater(new(0, End, 2000, 780));
        db.Save(new DiaryEntry(0, Day(-27), "Lunch", "Soup", 100, null, new Nutrition(80, 5, 10, 3)));
        db.Save(new DiaryEntry(0, Day(-1), "Lunch", "Unknown", 100, null, new Nutrition(400, null, null, 3)));
        db.Save(new DiaryEntry(0, End, "Lunch", "Chicken", 300, null, new Nutrition(510, 82, 0, 11)));
        var month = GoalWindow.Ending(End, true);
        var window = db.ReadGoalWindow(month);
        var rows = GoalWindow.Combine(window, null);
        Check(window.Length == 4 && rows.All(r => r.Cells.Select(c => c.Day)
            .SequenceEqual(Enumerable.Range(-27, 28).Select(Day))) &&
            rows[0].Cells[0].Mark == GoalMark.Below && rows[1].Cells[^2].Mark == GoalMark.Missing &&
            rows[1].Cells[^1].Mark == GoalMark.Above && rows[4].Cells[^1].Mark == GoalMark.At,
            "28 ordered dates, cross-year coverage, incomplete food, water");
        ConnectedDay Steps(int offset, double count) => new(Day(offset),
            new(ConnectedOverview.Info(HealthMeasure.Steps), HealthReadState.Available, new(count, [])));
        var connected = new ActivityWeek(End, [new(HealthMeasure.Steps,
            [Steps(-27, 7000), Steps(-20, 0), Steps(-12, 7600), Steps(-4, 9500)])], recorded);
        var steps = GoalWindow.Combine(window, connected).Last();
        Check(steps.Cells.Length == 28 && steps.Cells[0].Mark == GoalMark.At &&
            steps.Cells[7].Mark == GoalMark.Below && steps.Cells[15].Target == 8000 &&
            steps.Cells[23].Target == 9000 && steps.Cells[27].Mark == GoalMark.Missing &&
            steps.Reached == 2 && steps.Compared == 4,
            "four weeks of watch data use the right dates, count zero and exclude missing readings");
        Check(month.Shift(-1, End).End == Day(-28) && month.Shift(1, End) == month &&
            GoalWindow.Ending(DateOnly.MinValue, true).First == DateOnly.MinValue, "window limits");
        var report = db.ReadWeeklyReport(End);
        Check(report.Recap!.Headline.Contains("2 of 7") && report.Recap.Highlights.Any(s => s.Contains("Water") && s.Contains("1 of 1"))
            && report.Recap.Highlights.Any(s => s.Contains("Protein") && s.Contains("1 of 1")) &&
            report.Workouts!.Current is { Sessions: 2, Minutes: 80, Days: 1, Goals: null } &&
            report.Workouts.Weeks[1].Goals?.Sessions == 4, "recap denominators, multiple sessions, historical goals");

        var settings = new DashboardSettings { Sections = Enum.GetValues<DashboardSection>().Reverse().ToArray(),
            Links = [DashboardLink.Recap, DashboardLink.Goals, DashboardLink.Workouts], LinkStyle = DashboardLinkStyle.Icons };
        db.SaveDashboardSettings(settings);
        using var backup = new MemoryStream();
        db.StageVerifiedBackup(backup, root, DateTimeOffset.Now);
        using var prepared = DiaryStore.PrepareAndroidBackup(backup, root);
        Check(prepared.Summary.WorkoutGoalChanges == 4, "weekly changes in preview");
        var restored = new DiaryStore(Path.Combine(root, "new.sqlite")) { PlanDay = () => today };
        restored.RestoreAndroidBackup(prepared, root, null);
        var layout = restored.ReadDashboardSettings();
        Check(layout.Sections.SequenceEqual(settings.Sections) && layout.Links.SequenceEqual(settings.Links)
            && layout.LinkStyle == DashboardLinkStyle.Icons && restored.ReadActivityHistory().Workouts.SequenceEqual(recorded.Workouts),
            "restored workout goals and card order");
        restored.CancelScheduledActivityGoals(Day(7), recorded);
        today = Day(7);
        Check(restored.ReadActivityGoals().Weekly == null && restored.ReadActivityGoals(Day(14)).Weekly?.RunningKm == 10 &&
            db.ReadActivityGoals().Weekly == week, "cancel workout-only change, retain following schedule");
        restored.CancelScheduledActivityGoals(Day(14), restored.ReadActivityHistory());
        Check(restored.ReadActivityGoals(Day(14)).Steps == 9000 && restored.ReadActivityGoals(Day(14)).Weekly == null,
            "cancel combined schedule");
        foreach (var invalid in new[] { """{"Steps":1}""", """{"Weekly":{"Minutes":-1}}""", """{"Weekly":{"Sessions":0}}""" })
        {
            Put("workout_goal_2027-01-02", invalid);
            try { using var archive = new MemoryStream(); db.StageVerifiedBackup(archive, root, DateTimeOffset.Now);
                throw new Exception("Malformed weekly backup passed verification."); }
            catch (InvalidDataException) { }
        }
    }

    private static void Performance()
    {
        var history = new ActivityGoalHistory(new(Weekly: new(60, 2, 6)), []);
        WorkoutSample[] samples = [new(Day(-1), 45, true, 5000), new(End, 15, true, null),
            new(Day(-7), 45, true, 6000), new(Day(-38), 90, false, null), new(Day(1), 100, false, null)];
        var stats = WorkoutPerformance.Create(End, samples, history);
        Check(stats.Current is { UnknownGoal: true, Met: 2, Compared: 2 } && stats.Weeks[1].Met == 1 &&
            stats.Comparison.Contains("incomplete") && stats.Comparison.Contains("+1 workout ·") && stats.Bests[0].Contains("90 min") &&
            stats.Bests[2].Contains("6 km") && stats.Consistency.Contains("2 of 4"), "no future best, incomplete runs");
        Check(WorkoutPerformance.Create(End, [..samples, new(End, 12, true, 2000)], history).Current is
            { Met: 3, Compared: 3, UnknownGoal: false }, "known running total already meets goal");
        var empty = WorkoutPerformance.Create(End, [], new(new(), []));
        Check(empty.Bests.Length == 0 && empty.Current.Compared == 0, "no saved activity and no goals");
    }

    private static void LayoutAndSchedule()
    {
        var prior = JsonSerializer.Deserialize("""{"Order":[3,0,1,2,4,5],"Hidden":[2]}""", DiaryJsonContext.Default.DashboardSettings)!;
        Check(prior.IsValid && prior.Order[0] == DashboardShortcut.Barcode && prior.Links[2] == DashboardLink.Workouts &&
            prior.MoreLinks.Length == 6 && prior.MoreLinks.Contains(DashboardLink.Pantry) && prior.MoreLinks.Contains(DashboardLink.NewRecipe) &&
            (prior with { LinkStyle = DashboardLinkStyle.MoreOnly }).MoreLinks.Length == 9,
            "previous Dashboard defaults and hidden row");
        Check(!(prior with { Sections = [] }).IsValid && !(prior with { LinkStyle = (DashboardLinkStyle)99 }).IsValid &&
            !(prior with { Links = [DashboardLink.Goals, DashboardLink.Recap, DashboardLink.Goals] }).IsValid, "invalid configuration");
        var schedule = RecapSchedule.FromSettings(-1, 1440);
        var monday = new DateTime(2026, 12, 21, 9, 0, 0);
        var day = DateOnly.FromDateTime(monday).DayNumber;
        Check(schedule.Check(monday.AddMinutes(-1), -1, TimeZoneInfo.Utc) == (monday, false) &&
            schedule.Check(monday.AddHours(2), -1, TimeZoneInfo.Utc) == (monday.AddDays(7), true) &&
            schedule.Check(monday, day, TimeZoneInfo.Utc) == (monday.AddDays(7), false) &&
            schedule.Check(monday.AddDays(1), -1, TimeZoneInfo.Utc) == (monday.AddDays(7), false),
            "local weekly timing, late same-day reminder, no duplicates");
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        Check(new RecapSchedule(DayOfWeek.Sunday, new(2, 30)).Check(new DateTime(2026, 3, 7), -1, zone).Next ==
            new DateTime(2026, 3, 8, 3, 0, 0), "spring gap moves to next local minute");
    }
}
