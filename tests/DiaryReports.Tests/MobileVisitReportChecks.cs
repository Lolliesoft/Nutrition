using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;
using DiaryEntry = CalorieContext.Mobile.DiaryEntry;

internal static class MobileVisitReportChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Health report. " + message);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-report-");
        try
        {
            var diary = new DiaryStore(Path.Combine(folder.FullName, "visit.db"));
            DateOnly end = new(2026, 12, 18);
            var start = end.AddDays(-6);
            var options = new VisitOptions(start, end);
            Check(diary.ReadVisitReport(options).Count == 0 && (options with { Through = start.AddDays(-1) }).Error != null
                && (options with { From = end.AddDays(-366) }).Error != null, "Empty report and invalid dates");
            diary.SaveWeight(new(start, 165, WeightUnit.Pounds));
            diary.SaveWeight(new(end, 75, WeightUnit.Kilograms));
            diary.SaveActivity(new(0, end, "Walk", 34));
            diary.Save(new DiaryEntry(0, start, "Dinner", "Meal", null, null, new(310, 12, 30, 10)));
            diary.Save(new DiaryEntry(0, end, "Lunch", "Meal", null, null, new(null, 22, 32, 20)));
            diary.Save(new DiaryEntry(0, end, "Lunch", "Plan", null, null, new(500, 200, 40, 1)), EntryDestination.Draft);
            Check(diary.TrySaveBiometric(null, new(0, BioMetric.Pressure, end, 600, 118, "mmHg", 74, 66, "Seated", "Private reading")), "Pressure");
            diary.SaveLabResult(new(0, end, "Example test", "<0.3", "mg/L", "0-2", "Lab") { ReportedCritical = true });
            diary.SaveLabResult(new(0, end.AddDays(1), "Outside", "12", "mg", "", ""));
            var medicine = new SavedMedication(Guid.NewGuid(), "Example", "One");
            diary.SaveMedication(medicine, false);
            diary.LogMedication(end, medicine.Id, Guid.NewGuid(), new TimeOnly(11, 0));
            diary.SaveMedicationChange(new(0, start, "Example", MedicationChangeKind.Noted, "Private change"));
            diary.SaveDiaryNote(end, "Private day");
            var then = start.ToDateTime(new TimeOnly(10, 0));
            diary.SaveHealthEvent(new(0, 0, "demo-visit", "Review", HealthEventKind.Appointment, then, then.AddHours(1),
                false, TimeZoneInfo.Local.Id, "Location", "Private visit", HealthRepeatRule.Once, null, null));
            static string Flatten(VisitReport report) => string.Join(" ", report.Sections.SelectMany(s => s.Rows)
                .Select(r => r.Label + " " + r.Value + " " + r.Detail));
            var doc = diary.ReadVisitReport(options);
            string content = Flatten(doc);
            Check(!content.Contains("Private") && !content.Contains("Outside") && !content.Contains("Location") &&
                content.Contains("Review") && content.Contains("118/74 mmHg") && content.Contains("Pulse 66 bpm") &&
                content.Contains("<0.3 mg/L") && content.Contains(HealthLabResult.CriticalLabel) &&
                content.Contains("0-2") && content.Contains("One") && content.Contains("34 min"), "Privacy and faithful records");
            Check(content.Contains("310 kcal") && content.Contains("17 g") && content.Contains("1 of 2 food days")
                && doc.Sections.Single(s => s.Name == "Weight").Rows.Length == 2, "Per-field coverage and weights");
            var optIn = diary.ReadVisitReport(options with { Notes = true, Name = " Example Person " });
            Check(optIn.Person == "Example Person" && new[] { "Private day", "Private reading", "Private change", "Private visit" }
                .All(Flatten(optIn).Contains), "Notes require consent");
            var labOnly = new VisitOptions(start, end, false, false, false, false, true, false, false);
            Check(diary.ReadVisitReport(labOnly).Sections is [{ Name: "Lab results", Rows.Length: 1 }] &&
                (labOnly with { Labs = false }).Error != null, "Selected sections only");
            diary.SaveDiaryNote(end, "New note");
            Check(!Flatten(optIn).Contains("New note"), "Preview stays fixed");
            Console.WriteLine("Android appointment report passed for date and section filters, privacy, labs, coverage and preview consistency.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
