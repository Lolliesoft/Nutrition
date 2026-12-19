using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileTargetReviewChecks
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Target review · " + message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("Expected conflicting target change to fail.");
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("cc-review-targets-");
        try
        {
            var today = new DateOnly(2027, 12, 24);
            var start = today.AddDays(2);
            var clock = today;
            string path = Path.Combine(dir.FullName, "diary.db");
            var store = new DiaryStore(path) { PlanDay = () => clock };
            DiaryTargets baseline = new(2000, 110, 260, 65);
            store.SaveTargetEdits(default, baseline);
            store.SaveWaterGoal(2150);
            var targets = new DayPlan(new(2250, 135, 280, 70), 2400);
            var overlay = new DayPlan(default, 2900);
            store.SaveTargetSchedule(store.ReadTargetEdit(start, true), overlay, 2, 5);
            var preview = store.PreviewTargetSchedule(store.ReadTargetEdit(start, false), targets, 2, 1);
            Check(preview is { Differences.Length: 14, WeekCount: 2, DayCount: 0 } &&
                preview.Differences[0].Before.Effective.Targets == baseline &&
                preview.Differences[0].After.Effective is { Water: 2900 } changed && changed.Targets == targets.Targets &&
                preview.Differences[1].After.Effective.Water == 2400 && store.ReadDayWithTargets(start).Targets == baseline,
                "preview includes effective targets and leaves storage alone");
            store.CommitTargetReview(preview);
            Reject(() => store.CommitTargetReview(preview));
            Check(store.ReadDailyOverview(start, today).WeeklyBudget == null, "opt-in default");
            store.SaveDashboardSettings(new DashboardSettings { WeeklyBudgetButton = true });
            var week = new ReviewPeriod(start, start.AddDays(6));
            store.Save(new(0, start, "Lunch", "Lunch", 100, null, new(1400, 115, 0, 30)));
            store.Save(new(0, start, "Dinner", "Dinner", 150, null, new(650, 35, 40, 12)), EntryDestination.Draft);
            store.SaveWater(new(0, start, 2000, 500));
            var overview = store.ReadDailyOverview(start.AddDays(2), today);
            Check(overview.WeeklyBudget is { Budget: { Balance: 14350, Target: 15750 } } b && b.Period == week &&
                b.Budget == CalorieBudget.From(store.ReadRecap(week).Days), "dashboard matches shared recap and custom week");
            var budget = store.ReadTargetBudget(week);
            Check(budget is { ProjectedTotal: 2050, ProjectedBalance: 13700, Drafts.EntryCount: 1 } &&
                budget.Budget == overview.WeeklyBudget!.Budget, "separate forecast");
            store.AddPlanToDiary(start, store.ReadMealPlan(start).Draft);
            Check(store.ReadTargetBudget(week) is { Drafts.EntryCount: 0, ProjectedBalance: null, Budget.Balance: 13700 },
                "logged drafts never count twice");
            store.Save(new(0, start.AddDays(1), "Snacks", "Unknown", 30, null, new(null, 5, 20, 0)), EntryDestination.Draft);
            Check(store.ReadTargetBudget(week) is { Drafts.IsComplete: false, ProjectedTotal: null, Budget.Balance: 13700 },
                "partial draft leaves the actual untouched");
            store.Save(new(0, start.AddDays(1), "Breakfast", "Food", 100, null, new(0, null, 0, 0)));
            foreach (int weeks in new[] { 4, 8, 12 })
            {
                var result = store.ReadTargetHistory(week.Last, weeks);
                Check(result.Length == weeks && result[0].Period.First == start.AddDays(7 - 7 * weeks)
                    && result[0].Comparisons[0].Count == 0 && result[^1].Period == week
                    && result[^1].Comparisons[0] is { Met: 2, Count: 2 }
                    && result[^1].Comparisons[1] is { Met: 1, Count: 1 }
                    && result[^1].Comparisons[4] is { Met: 0, Count: 1 }, "coverage, zero, missing and water");
            }
            var summary = store.ReadWeeklyReport(week.Last);
            var pdf = ReviewDocument.Build(summary.Summary, RecapSections.Targets, summary);
            Check(pdf.Tables.Length == 2 && pdf.Tables[0].Rows[0][3].Replace(",", "") == "2050"
                && pdf.Tables[1].Rows.Length == 7 && pdf.Tables[1].Labels.Length == 5 &&
                pdf.Tables.All(table => table.Widths.Sum() == 528) && pdf.Subtitle == "", "standalone PDF section");
            var month = store.ReadRecap(new(start, start.AddDays(30)));
            var full = ReviewDocument.Build(month, RecapSections.Targets | RecapSections.Water);
            Check(full.Tables.Single(t => t.Name == "Calorie budget").Rows.Length == 6 &&
                full.Tables.Single(t => t.Name == "Daily target schedule").Rows is { Length: 31 } rows &&
                rows[0].Length == 6 && rows[0][5] != rows[1][5] &&
                ReviewDocument.Build(month, RecapSections.Nutrition).Tables.All(t => t.Name != "Calorie budget"),
                "month, partial weeks and water opt-in");

            var to = start.AddDays(28);
            Reject(() => store.PreviewTargetTransfer(start, start.AddDays(7), 2, false));
            Reject(() => store.PreviewTargetTransfer(start.AddDays(1), to, 1, true));
            var copy = store.PreviewTargetTransfer(start, to, 2, false);
            Check(copy is { DayCount: 4, WeekCount: 2, Differences.Length: 14 }, "copy preview includes day and week layers");
            store.CommitTargetReview(copy);
            Check(store.ReadDayWithTargets(start).Targets == targets.Targets &&
                store.ReadDailyOverview(to, today).CustomDay && store.ReadDay(to).Count == 0 &&
                store.ReadTargetEdit(to, true).Existing == overlay, "copy excludes diary and keeps inheritance");
            Reject(() => store.PreviewTargetTransfer(start, to, 2, true));
            var final = to.AddDays(21);
            var move = store.PreviewTargetTransfer(to, final, 2, true);
            store.CommitTargetReview(move);
            Check(store.ReadDayWithTargets(to).Targets == baseline && store.ReadTargetEdit(final, true).Existing == overlay,
                "move both layers");
            var reopened = new DiaryStore(path) { PlanDay = () => clock };
            var undo = reopened.PreviewTargetUndo();
            Check(undo.Differences.Length == 28 && reopened.ReadTargetMonth(to).CanUndo, "persistent undo");
            using var bytes = new MemoryStream();
            store.StageVerifiedBackup(bytes, dir.FullName, DateTimeOffset.Now);
            using var prepared = DiaryStore.PrepareAndroidBackup(bytes, dir.FullName);
            var restore = new DiaryStore(Path.Combine(dir.FullName, "restore.db")) { PlanDay = () => clock };
            restore.RestoreAndroidBackup(prepared, dir.FullName, null);
            Check(restore.ReadDashboardSettings().WeeklyBudgetButton && restore.PreviewTargetUndo().UndoId == undo.UndoId,
                "backup restores budget shortcut and undo");
            reopened.CommitTargetReview(undo);
            Check(reopened.ReadTargetEdit(to, true).Existing == overlay && reopened.ReadDayWithTargets(final).Targets == baseline
                && !reopened.ReadTargetMonth(to).CanUndo, "undo move atomically");
            Reject(() => reopened.CommitTargetReview(undo));
            var stale = store.PreviewTargetTransfer(to, final, 2, false);
            store.SaveTargetSchedule(store.ReadTargetEdit(to.AddDays(2), true), new(default, 2550), 1, 1);
            Reject(() => store.CommitTargetReview(stale));
            Check(store.ReadDayWithTargets(final).Targets == baseline, "stale source blocks all writes");
            var remove = store.PreviewTargetSchedule(store.ReadTargetEdit(to, false), null, 2, 1);
            store.CommitTargetReview(remove);
            Check(store.ReadDayWithTargets(to).Targets == baseline && store.ReadTargetEdit(to, true).Existing == overlay,
                "remove weekly settings only");
            var restoreRemoved = store.PreviewTargetUndo();
            clock = to;
            Reject(() => store.CommitTargetReview(restoreRemoved));
            Check(!store.ReadTargetMonth(to).CanUndo, "undo expires when week starts");
            Reject(() => store.PreviewTargetTransfer(start, final, 2, true));
            store.CommitTargetReview(store.PreviewTargetTransfer(start, final, 2, false));
            Check(store.ReadDayWithTargets(final).Targets == targets.Targets, "past schedules can be copied");
            Console.WriteLine("Android v0.7.185–191 passed for Dashboard, projections, review, undo, transfers, charts and PDFs.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }
}
