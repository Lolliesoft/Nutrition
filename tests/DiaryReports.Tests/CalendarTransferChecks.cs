using CalorieContext.Core;
using CalorieContext.Mobile;
using NutritionDiary.Wpf;

internal static partial class AndroidDiaryTransferChecks
{
    private static void CheckScheduleTools(Microsoft.Data.Sqlite.SqliteConnection db, DateOnly today, DateOnly monday)
    {
        var sat = monday.AddDays(5);
        var weekends = TargetRecurrence.Dates(sat, 2, TargetRecurrence.Preset(sat, true), false);
        Check(weekends.SequenceEqual(new[] { sat, sat.AddDays(1), sat.AddDays(7), sat.AddDays(8) }), "Saturday first mask");
        Equal(60, TargetRecurrence.Dates(sat, 12, TargetRecurrence.Preset(sat, false), false).Length, "12 weekdays cycles");
        Throws<ArgumentException>(() => TargetRecurrence.Dates(sat, 13, 1, true), "repeat cap");
        Throws<ArgumentException>(() => TargetRecurrence.Dates(DateOnly.MaxValue, 2, 1, false), "end of calendar");

        var dest = monday.AddDays(21);
        Throws<InvalidOperationException>(() => CalendarEdits.Transfer(db, monday.AddDays(2), dest, 1, true, today), "partial move");
        Throws<InvalidOperationException>(() => CalendarEdits.Transfer(db, monday, monday.AddDays(2), 1, false, today), "overlap");
        var copy = CalendarEdits.Transfer(db, monday, dest, 1, false, today);
        var custom = new ScheduledValues(new(null, null, null, null), 2300);
        CalendarEdits.Plan(db, dest, false, custom, 2, TargetRecurrence.Preset(dest, true), today).Commit(db, today);
        Throws<InvalidOperationException>(() => copy.Commit(db, today), "changed destination after preview");
        Throws<InvalidOperationException>(() => CalendarEdits.Transfer(db, monday, dest, 1, false, today), "busy destination");
        Check(WindowsTargetCalendar.ForDate(db, dest.AddDays(5)).Day?.Values == custom, "repeat confirmed");
        CalendarEdits.Undo(db, today).Commit(db, today);
        CalendarEdits.Transfer(db, monday, dest, 1, false, today).Commit(db, today);
        Check(WindowsTargetCalendar.ForDate(db, dest).Effective == WindowsTargetCalendar.ForDate(db, monday).Effective,
            "copy week, split and custom days");
        CalendarEdits.Undo(db, today).Commit(db, today);
        CalendarEdits.Transfer(db, monday, dest, 1, true, today).Commit(db, today);
        Check(WindowsTargetCalendar.ForDate(db, monday) is { Day: null, Week: null }, "move clears origin");
        var undo = CalendarEdits.Undo(db, today);
        Throws<InvalidOperationException>(() => undo.Commit(db, monday), "no undo of a started week");
        undo.Commit(db, today);
        Throws<InvalidOperationException>(() => undo.Commit(db, today), "undo once");
        Check(WindowsTargetCalendar.ForDate(db, dest) is { Day: null, Week: null }, "undo restores destination");
        var january = new DateOnly(2024, 1, 1);
        var leapYear = MonthWindow.Custom(january, january.AddDays(365), today, today);
        Check(leapYear.Ranges().Count() == 2 && leapYear.FileName.Contains("2024-12-31"), "366-day comparison");
        Throws<ArgumentException>(() => MonthWindow.Custom(january, january.AddDays(366), today, today), "annual bound");
        Throws<ArgumentException>(() => MonthWindow.Custom(today, today, monday, today), "reversed reference range");
        Throws<ArgumentException>(() => MonthWindow.Custom(monday, today, today, today), "reversed selected range");
        var rolling = MonthWindow.Recent(january, 30);
        Check(rolling.Period.Contains("2023") && rolling.Period.Contains("2024") && rolling.Start.DayNumber ==
            rolling.PreviousEnd!.Value.DayNumber + 1 && rolling.End == january, "rolling ranges and year changes");
        Check(MonthWindow.FullMonths(january, january.AddMonths(1)).PreviousEnd == new DateOnly(2024, 2, 29),
            "independent full months include leap day");
        var leap = MonthWindow.For(new(2024, 3, 1), new(2024, 3, 30));
        Check(leap.PreviousEnd == new DateOnly(2024, 2, 29) && leap.End.Day == 30, "leap month cutoff");
        var report = NutritionComparison.Create(leap, Enumerable.Range(1, 4).Select(i => new NutritionDate(
            new(2024, 3, i), new(1800, 0, null, 70), new(i == 4 ? null : 1600, 0, 20, 70), i < 3, custom, null)).ToArray());
        Check(report.Metrics[0] is { Pairs: 3, Pattern: "Higher on 3/3" } && report.Metrics[1] is { Pairs: 4, Plan: 0 } &&
            report.Metrics[2].Pairs == 0 && report.Metrics[4].LoggedDays == 0, "paired days, true zero and missing values");
        Console.WriteLine("v0.7.201–207 schedule preview, repeats, moves, undo and comparisons passed.");
    }

    private static void CheckCalendarExchange(string directory)
    {
        DateOnly today = new(2026, 12, 18), monday = new(2026, 12, 28), end = monday.AddDays(6);
        var phone = new DiaryStore(Path.Combine(directory, "calendar-phone.db")) { PlanDay = () => today };
        phone.SaveTargetEdits(default, new(2000, 125, 220, 60));
        phone.SaveWaterGoal(2300);
        var split = new MacroSplit(20, 50);
        var training = new DayPlan(split.Calculate(2300)!.Value, 2750, split);
        var baseline = new DayPlan(new(2100, 120, 250, 75), 2400);
        phone.SaveWeekTargets(phone.ReadTargetEdit(monday, false), baseline);
        phone.SaveTargetSchedule(phone.ReadTargetEdit(monday, true), training, 1, 5);
        phone.SaveTargetSchedule(phone.ReadTargetEdit(end, true), new DayPlan(default, 1925), 1, 1);
        phone.ChangeTargetTemplate("Training", null, training);
        var path = Path.Combine(directory, "calendar-windows.db");
        using var db = Open(path);
        CreateWindowsTables(db);
        AndroidDiaryImport.CreateTable(db);
        var windows = new AndroidDiaryImport(path);
        const string secret = "Example target transfer for tests";
        static AndroidDiaryFile Exchange(AndroidDiaryFile item, DiaryTransferSource source)
        {
            using var stream = new MemoryStream();
            EncryptedDiaryFile.Write(stream, item, source, secret);
            stream.Position = 0;
            return EncryptedDiaryFile.Read(stream, source, secret);
        }

        var bundle = DiaryExportContent.Options.Single(x => x.IncludeCalendar && x.IncludeTemplates);
        var reviewed = phone.PreviewCalendarExport(monday.AddDays(1), end.AddDays(-2), bundle);
        Check(reviewed.Expanded && reviewed.File.Start == monday && reviewed.File.End == end &&
            reviewed.File.Calendar.Length == 5 && !reviewed.File.HasDiaryContents && reviewed.File.Targets == null,
            "expand both boundaries and include newly covered days and templates only");
        var checkedPackage = Exchange(reviewed.File, DiaryTransferSource.Android);
        Equal(5, windows.PreviewTransfer(checkedPackage).Calendar.Length, "combined preview ready for Windows");
        Throws<ArgumentException>(() => phone.PreviewCalendarExport(monday, end, DiaryExportContent.Options[0]), "no diary mode in target preview");
        Throws<InvalidDataException>(() => windows.PreviewCalendarExport(monday, end, bundle), "empty preview");
        var first = Exchange(phone.ReadDiaryTransfer(monday, end, includeDiary: false, includeCalendar: true), DiaryTransferSource.Android);
        Equal(4, first.Calendar.Length, "three day exceptions plus the whole week");
        Check(first.HasContents && !first.HasDiaryContents && first.Targets == null &&
            first.Calendar.All(t => t.Template == null), "schedule does not expose profile, templates or diary");
        Throws<InvalidDataException>(() => phone.ReadDiaryTransfer(monday.AddDays(1), end, includeCalendar: true), "partial week");
        var preview = windows.PreviewTransfer(first);
        var choices = CalendarReviewRow.Decisions(CalendarReviewRow.Make(preview.Calendar, null));
        Check(choices.All(c => c.UseIncoming), "select additions");
        Equal(4, windows.Apply(first, new HashSet<Guid>(), calendarChoices: choices).Calendar.Applied, "import four target layers");
        Equal(0, windows.PreviewTransfer(first).Calendar.Length, "identical replay");
        var snapshot = WindowsTargetCalendar.Snapshot(db, end);
        Check(snapshot.Selected.Effective.Targets.Calories == 2100 && snapshot.Selected.Effective.Water == 1925, "nutrition and water inherit separately");
        Check(snapshot.Current.Budget == 15100 && snapshot.Current.Start == monday, "calendar honors week across new year");
        Equal(0, snapshot.Current.Results(0).Count, "empty days excluded");
        Execute(db, """
            INSERT INTO entries(day,meal,name,serving,quantity,calories,protein,carbs,fat) VALUES
              ('2026-12-28','Breakfast','A','g',100,1700,130,190,60),('2026-12-29','Lunch','B','g',100,2200,110,250,50);
            INSERT INTO meal_plan_entries(day,meal,name,serving,quantity,calories) VALUES('2026-12-30','Dinner','C','g',100,450);
            INSERT INTO daily VALUES('2026-12-28',11);
            """);
        snapshot = WindowsTargetCalendar.Snapshot(db, monday);
        var priorWeek = WindowsTargetCalendar.Snapshot(db, monday.AddDays(-3), monday.AddDays(-5));
        Check(priorWeek.Current.Start == monday.AddDays(-5) && priorWeek.Current.End == monday.AddDays(1) &&
            priorWeek.Current.Logged == 3900, "trend selection retains its midweek anchor");
        Throws<ArgumentException>(() => WindowsTargetCalendar.Snapshot(db, monday, monday.AddDays(-7)), "out-of-range trend week");
        Equal((1, 2), snapshot.Current.Results(0), "calories at or below target");
        Equal((1, 2), snapshot.Current.Results(1), "protein at or above target");
        Equal((1, 1), snapshot.Current.Results(4), "cups and mL agree");
        Check(snapshot.Current.Balance == 11200 && snapshot.Current.Projection == 10750, "project drafts separately");
        var shortcut = WindowsTargetCalendar.DiaryWeek(db, end);
        Check(shortcut.Balance == snapshot.Current.Balance && shortcut.Days.Last().Plan is { NutritionSource: "Week", WaterSource: "Day" },
            "dashboard budget and sources");
        CheckScheduleTools(db, today, monday);
        var before = WindowsTargetCalendar.MonthReport(db, monday, end);
        Check(before.Metrics[0] is { LoggedDays: 2, Logged: 1950, Pairs: 0 } && before.Metrics[4].LoggedDays == 1,
            "no pairing of different dates or unrecorded water");
        Execute(db, "INSERT INTO meal_plan_entries(day,meal,name,serving,quantity,calories) VALUES('2026-12-28','Lunch','Test','g',100,1600)");
        using (var tx = db.BeginTransaction())
        {
            MonthlyFoodStorage.RecordWindowsPlan(tx, "2026-12-28");
            tx.Commit();
        }
        Execute(db, "DELETE FROM meal_plan_entries WHERE day='2026-12-28'");
        var after = WindowsTargetCalendar.MonthReport(db, monday, end);
        Check(after.Metrics[0] is { Plan: 1600, Actual: 1700, Pairs: 1 } && after.Metrics[1].Pairs == 0 &&
            after.Metrics[4].Logged == 2750, "reference totals remain after logging and unreported protein stays unknown");
        Execute(db, """
            UPDATE entries SET sodium=0,satfat=3,cholesterol=45,fiber=7,potassium=230,
                additional_nutrients='{"VitaminD":2.5,"Iron":3,"Magnesium":30}' WHERE day='2026-12-28';
            UPDATE entries SET sodium=NULL,additional_nutrients='malformed' WHERE day='2026-12-29';
            """);
        var view = WindowsTargetCalendar.NutritionReport(db, MonthWindow.Custom(monday, monday, monday.AddDays(1), monday.AddDays(1)));
        Check(view.Metrics.Single(m => m.Name == "Sodium") is { Logged: 0, Previous: null, ComparisonMissingDays: 1 } &&
            view.Metrics.Single(m => m.Name == "Fibre").Logged == 7 && view.Metrics.Single(m => m.Name == "Potassium").Logged == 230 &&
            view.Metrics.Single(m => m.Name == "Vitamin D") is { Logged: 2.5, ComparisonMissingDays: 1 } &&
            view.Metrics.Single(m => m.Name == "Calories").Previous == 2200 &&
            view.GapDays("Sodium", true).Single().Gaps.Single().Name == "B", "Windows snapshot coverage and malformed extras");
        Execute(db, "UPDATE entries SET additional_nutrients=NULL");
        Execute(db, "UPDATE meal_plan_entries SET calories=NULL");
        Check(WindowsTargetCalendar.Snapshot(db, monday).Current is { Balance: 11200, Projection: null }, "unknown draft calories");
        Execute(db, "UPDATE entries SET calories=NULL WHERE day='2026-12-28'");
        Check(WindowsTargetCalendar.Snapshot(db, monday).Current.Balance == null, "unknown logged calories");
        var template = Exchange(phone.ReadDiaryTransfer(today, today, includeDiary: false, includeTemplates: true), DiaryTransferSource.Android);
        var templateChoices = CalendarReviewRow.Decisions(CalendarReviewRow.Make(windows.PreviewTransfer(template).Calendar, null));
        windows.Apply(template, new HashSet<Guid>(), calendarChoices: templateChoices);
        var back = windows.PreviewCalendarExport(monday.AddDays(5), end, bundle);
        Check(back.Expanded && back.File.Calendar.Length == 5 && back.File.Start == monday, "desktop bundle expands");
        using var replay = WindowsBackup.FromDiaryTransfer(Exchange(back.File, DiaryTransferSource.Windows));
        Check(phone.PreviewImport(replay).CalendarChanges.Length == 0, "reviewed return is idempotent");
        Check(ReviewDocument.Monthly(phone.ReadMonthReport(today)).Tables.All(x => x.Widths.Sum() == 528),
            "printable phone tables");
        var old = WindowsTargetCalendar.Snapshot(db, monday).Templates.Single();
        Equal(new ScheduledSplit(20, 50), old.Values.Split, "percentage split preserved");
        var updated = old with { Template = "TRAINING", Values = old.Values with { Water = 3100 } };
        WindowsTargetCalendar.Save(db, updated, old, false, today);
        var savedDay = snapshot.Selected.Day!;
        var replacement = savedDay with { Values = updated.Values };
        WindowsTargetCalendar.Save(db, replacement, savedDay, false, today);
        Throws<InvalidOperationException>(() => WindowsTargetCalendar.Save(db, savedDay, savedDay, false, today), "stale editor");
        Throws<InvalidOperationException>(() => WindowsTargetCalendar.Save(db, savedDay with { Week = true, Start = end }, null, false, today), "overlap");
        Throws<AndroidDiaryReviewRequiredException>(() => windows.Apply(first, new HashSet<Guid>(), calendarChoices: choices), "stale review");
        var conflict = CalendarReviewRow.Make(windows.PreviewTransfer(first).Calendar, null).Single();
        Check(!conflict.Take && conflict.Change.Allowed, "keep local by default");
        var blocked = windows.PreviewTransfer(new(monday, end.AddDays(6), [])
            { Calendar = [savedDay with { Week = true, Start = end }] }).Calendar.Single();
        Check(!blocked.Allowed && blocked.Overlap == monday, "overlaps are blocked");

        var outgoing = windows.ReadForExport(monday, end, includeDiary: false, includeCalendar: true, includeTemplates: true);
        using var incoming = WindowsBackup.FromDiaryTransfer(Exchange(outgoing, DiaryTransferSource.Windows));
        var differences = phone.PreviewImport(incoming).CalendarChanges;
        Equal(2, differences.Length, "return only the changed day and template");
        var approved = differences.Select(c => new CalendarChoice(c, true)).ToArray();
        phone.ChangeTargetTemplate("Training", new TargetTemplate("Training", training), training with { Water = 2600 });
        Throws<DiaryReviewRequiredException>(() => phone.Import(incoming, false, WindowsImportSections.Calendar, calendarChoices: approved),
            "changed since review");
        Equal(training, phone.ReadTargetEdit(monday, true).Existing, "no partial import after conflict");
        approved = phone.PreviewImport(incoming).CalendarChanges.Select(c => new CalendarChoice(c, true)).ToArray();
        Equal(2, phone.Import(incoming, false, WindowsImportSections.Calendar, calendarChoices: approved).Calendar.Applied, "return to Android");
        Check(phone.ReadTargetEdit(monday, true).Existing == (training with { Water = 3100 }) &&
            phone.ReadTargetEdit(monday, true).Templates.Single().Values.Water == 3100, "return preserved split and water");
        Equal(0, phone.PreviewImport(incoming).CalendarChanges.Length, "return replay");
        Check(!phone.ReadTargetMonth(monday).CanUndo, "clear stale undo after calendar import");

        using var bytes = new MemoryStream();
        phone.StageVerifiedBackup(bytes, directory, DateTimeOffset.Now);
        using var backup = DiaryStore.PrepareAndroidBackup(bytes, directory);
        var restored = new DiaryStore(Path.Combine(directory, "calendar-restore.db")) { PlanDay = () => end.AddDays(1) };
        restored.RestoreAndroidBackup(backup, directory, null);
        Check(restored.ReadTargetEdit(monday, true).Existing == (training with { Water = 3100 }) &&
            restored.ReadTargetEdit(end, true).Templates.Single().Values.Water == 3100, "restored historical plans and templates");
        Check(restored.ReadDiaryTransfer(monday, end, includeDiary: false, includeCalendar: true).Calendar.Length == 4,
            "historical re-export");
        using var invalid = new MemoryStream();
        Throws<InvalidDataException>(() => (first with { Calendar = [savedDay, savedDay] }).Write(invalid), "duplicate date");
        Throws<InvalidDataException>(() => (first with { Calendar = [old, updated] }).Write(invalid), "duplicate template");
        Throws<InvalidDataException>(() => (first with { Calendar = [savedDay with { Values = savedDay.Values with { Water = 10000 } }] }).Write(invalid), "water limit");
        Throws<InvalidDataException>(() => (first with { Calendar = [savedDay with { Values = savedDay.Values with { Split = new(45, 45) } }] }).Write(invalid), "inconsistent split");
        Console.WriteLine("v0.7.192–200 calendar transfer, conflicts, target templates, backup, trends and budgets passed.");
    }
}
