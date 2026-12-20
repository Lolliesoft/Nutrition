using CalorieContext.Core;
using CalorieContext.Mobile;
using NutritionDiary.Wpf;

internal static partial class AndroidDiaryTransferChecks
{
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
        Execute(db, "UPDATE meal_plan_entries SET calories=NULL");
        Check(WindowsTargetCalendar.Snapshot(db, monday).Current is { Balance: 11200, Projection: null }, "unknown draft calories");
        Execute(db, "UPDATE entries SET calories=NULL WHERE day='2026-12-28'");
        Check(WindowsTargetCalendar.Snapshot(db, monday).Current.Balance == null, "unknown logged calories");
        var template = Exchange(phone.ReadDiaryTransfer(today, today, includeDiary: false, includeTemplates: true), DiaryTransferSource.Android);
        var templateChoices = CalendarReviewRow.Decisions(CalendarReviewRow.Make(windows.PreviewTransfer(template).Calendar, null));
        windows.Apply(template, new HashSet<Guid>(), calendarChoices: templateChoices);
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
