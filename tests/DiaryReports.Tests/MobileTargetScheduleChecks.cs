using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileTargetScheduleChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Target schedule · " + reason);
    }

    private static void Rejected<T>(Action action, string reason) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Accepted " + reason);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("cc-target-calendar-");
        try
        {
            var today = new DateOnly(2028, 2, 25);
            var start = today.AddDays(2);
            var path = Path.Combine(dir.FullName, "diary.db");
            var diary = new DiaryStore(path) { PlanDay = () => today };
            DiaryTargets profile = new(2100, 120, 210, 70);
            diary.SaveTargetEdits(default, profile);
            diary.SaveWaterGoal(2000);
            var weeks = diary.ReadTargetEdit(start, false);
            var macros = new MacroSplit(25, 45);
            var values = new DayPlan(macros.Calculate(2000)!.Value, 2200, macros);
            diary.SaveTargetSchedule(weeks, values, 3, 1);
            Check(diary.ReadTargetMonth(today).Dates.Length == 29 &&
                diary.ReadTargetMonth(start.AddDays(3)).Dates[0].Effective.Split == macros &&
                diary.ReadDayWithTargets(start.AddDays(20)).Targets == values.Targets &&
                diary.ReadDayWithTargets(start.AddDays(21)).Targets == profile, "three weeks cross leap February");
            Rejected<InvalidOperationException>(() => diary.SaveTargetSchedule(weeks, new(default, 2200), 3, 1), "stale write");
            Rejected<InvalidOperationException>(() => diary.SaveTargetSchedule(diary.ReadTargetEdit(start.AddDays(20), false),
                values, 2, 1), "overlap");
            Check(diary.ReadDayWithTargets(start.AddDays(27)).Targets == profile, "overlap is atomic");
            Rejected<ArgumentException>(() => diary.SaveTargetSchedule(weeks, values, 13, 1), "too many weeks");
            var first = diary.ReadTargetEdit(start, true);
            Check(first.Fallback.Targets == values.Targets, "day inherits week");
            var template = diary.ChangeTargetTemplate("Training", null, new(default, 2700)).Single();
            Rejected<InvalidOperationException>(() => diary.ChangeTargetTemplate("training", null, values), "duplicate template");
            Rejected<ArgumentException>(() => diary.ChangeTargetTemplate(" ", null, values), "blank name");
            Rejected<ArgumentException>(() => diary.SaveTargetSchedule(first, new(default, null), 1, 1), "empty day");
            Rejected<ArgumentException>(() => diary.SaveTargetSchedule(first, values, 1, 0), "empty weekdays");
            diary.SaveTargetSchedule(first, template.Values, 2, 5);
            var dates = first.Selection(2, 5);
            Check(dates.SequenceEqual(new[] { start, start.AddDays(2), start.AddDays(7), start.AddDays(9) }),
                "selected weekdays only");
            Rejected<InvalidOperationException>(() => diary.SaveTargetSchedule(first, values, 2, 5), "stale date edit");
            var updated = diary.ChangeTargetTemplate("Training", template, values).Single();
            Rejected<InvalidOperationException>(() => diary.ChangeTargetTemplate("Training", template, null), "stale template deletion");
            var leap = diary.ReadTargetMonth(today).Dates[^1];
            Check(leap.Effective.Water == 2700 && leap.Effective.Targets == values.Targets && leap.NutritionSource == "Week"
                && leap.WaterSource == "Day" && diary.ReadDailyOverview(leap.Date, today).CustomDay &&
                diary.ReadTargetMonth(today).Dates[^2].Effective.Water == 2200, "one group and template independence");
            var single = new DayPlan(new(2300, 150, null, null), null);
            diary.SaveTargetSchedule(diary.ReadTargetEdit(start.AddDays(1), true), single, 1, 1);
            var recap = diary.ReadRecap(new(start, start.AddDays(6)));
            Check(recap.Days[1].Plan is { Water: 2200, Split: null } day && day.Targets == single.Targets &&
                diary.ReadDayWithTargets(start.AddDays(1)).Targets == day.Targets, "nutrition override clears inherited split");
            Check(diary.ReadTargetEdit(start, false).PreservedDays([start]) == 3, "override preview");
            diary.SaveTargetSchedule(diary.ReadTargetEdit(start, false), new(default, 2600), 1, 1);
            Check(diary.ReadTargetMonth(today).Dates[^1].Effective.Water == 2700 &&
                diary.ReadDayWithTargets(start).Targets == profile, "edit week preserves date overrides");
            diary.SaveTargetSchedule(diary.ReadTargetEdit(start, false), values, 1, 1);
            diary.Save(new DiaryEntry(0, start, "Lunch", "Logged", 100, null, new Nutrition(1800, 100, 0, 25)));
            diary.Save(new DiaryEntry(0, start.AddDays(1), "Dinner", "Other", 100, null, new Nutrition(2400, null, 5, 40)));
            diary.SaveWater(new(0, start, 1500, 600));
            var period = new ReviewPeriod(start, start.AddDays(6));
            var performance = TargetPerformance.From(diary.ReadRecap(period));
            Check(performance.Budget is { Target: 14300, Logged: 4200, Balance: 10100, LoggedDays: 2, Average.Amount: 2100 } &&
                performance.Comparisons[0] is { Count: 2, Met: 1, TargetMean: 2150, LoggedMean: 2100 } &&
                performance.Comparisons[1].Count == 1 && performance.Comparisons[2].LoggedMean == 0 &&
                performance.Comparisons[4].TargetMean == 2700, "weekly budget and matched dates by nutrient");
            var partial = recap.Days.ToArray();
            partial[2] = partial[2] with { Calories = new(230, 1, 2) };
            Check(CalorieBudget.From(partial) is { Logged: 230, PartialDays: 1, Balance: null, Average.Amount: null },
                "partial calories never imply remaining allowance");
            partial[2] = partial[2] with { Plan = default, Calories = new(0, 1, 1) };
            Check(CalorieBudget.From(partial) is { Target: null, TargetDays: 6, Balance: null, Average.Amount: 0 },
                "no invented budget and measured zero");
            var excess = recap.Days.Select(d => d with { Calories = new(2100, 1, 1) }).ToArray();
            Check(CalorieBudget.From(excess) is { Balance: -400, Average.Amount: 2100 },
                "overspending is visible even when the progress bar is full");
            using var bytes = new MemoryStream();
            diary.StageVerifiedBackup(bytes, dir.FullName, DateTimeOffset.Now);
            using var prepared = DiaryStore.PrepareAndroidBackup(bytes, dir.FullName);
            var restored = new DiaryStore(Path.Combine(dir.FullName, "restored.db")) { PlanDay = () => today };
            restored.RestoreAndroidBackup(prepared, dir.FullName, null);
            Check(prepared.Summary is { PlannedWeeks: 3, CustomTargetDays: 5, TargetTemplates: 1 } &&
                restored.ReadTargetEdit(start, true).Templates.Single() == updated &&
                TargetPerformance.From(restored.ReadRecap(period)).Budget == performance.Budget &&
                restored.ReadTargetMonth(today).Dates[^1] == leap, "restore preview and round trip");
            Check(restored.ChangeTargetTemplate("Training", updated, null).Length == 0, "delete template");
            restored.SaveTargetSchedule(restored.ReadTargetEdit(start, true), null, 2, 5);
            Check(restored.ReadTargetMonth(start).Dates[^1].Effective.Water == 2200 &&
                restored.ReadDayWithTargets(start.AddDays(1)).Targets == single.Targets, "remove selected days only");
            restored.SaveTargetSchedule(restored.ReadTargetEdit(start, false), null, 3, 1);
            Check(restored.ReadDayWithTargets(start).Targets == profile &&
                restored.ReadDayWithTargets(start.AddDays(1)).Targets == single.Targets, "remove weeks and preserve days");
            var far = start.AddDays(150);
            var many = restored.ReadTargetEdit(far, false);
            restored.SaveTargetSchedule(many, values, 12, 1);
            Check(restored.ReadTargetEdit(far, false).Weeks.Length == 12 &&
                restored.ReadDayWithTargets(far.AddDays(83)).Targets == values.Targets &&
                restored.ReadDayWithTargets(far.AddDays(84)).Targets == profile &&
                restored.ReadWeekPlanning().Period.First == today.AddDays(1), "twelve weeks do not block an earlier open week");
            var pattern = restored.ReadTargetEdit(far, true);
            restored.SaveTargetSchedule(pattern, new(default, 2800), 12, 0b1111111);
            Check(restored.ReadTargetEdit(far, true).Days.Count == 84 &&
                restored.ReadWeek(far.AddDays(83)).Days.All(d => d.Plan.Water == 2800 && d.Plan.Split == macros),
                "all weekday options for twelve weeks");
            var beforeChange = restored.ReadTargetEdit(far, true);
            restored.SaveWaterGoal(1800);
            Rejected<InvalidOperationException>(() => restored.SaveTargetSchedule(beforeChange, null, 12, 127), "changed profile");
            Check(restored.ReadTargetEdit(far, true).Days.Count == 84, "stale removal leaves all days intact");
            var stale = restored.ReadTargetEdit(today, true);
            restored.SaveTargetSchedule(stale, values, 1, 1);
            today = start;
            Rejected<InvalidOperationException>(() => restored.SaveTargetSchedule(restored.ReadTargetEdit(stale.Period.First, true),
                values, 1, 1), "past day");
            Rejected<InvalidOperationException>(() => diary.SaveWeekTargets(diary.ReadTargetEdit(start, false), null), "active week");
            using var db = new SqliteConnection($"Data Source={path}");
            db.Open();
            foreach (string key in new[] { "date_targets_2028-02-30", "target_template_training", "target_template_ " })
            {
                using var cmd = db.CreateCommand();
                cmd.CommandText = "INSERT INTO settings SELECT $key,value FROM settings WHERE key='target_template_Training';";
                cmd.Parameters.AddWithValue("$key", key);
                cmd.ExecuteNonQuery();
                Rejected<InvalidDataException>(() =>
                {
                    using var zip = new MemoryStream();
                    diary.StageVerifiedBackup(zip, dir.FullName, DateTimeOffset.Now);
                }, key);
                cmd.CommandText = "DELETE FROM settings WHERE key=$key;";
                cmd.ExecuteNonQuery();
            }
            Console.WriteLine("Android v0.7.178–184 passed for calendar, weeks, templates, weekday overrides, budget, performance and backups.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }
}
