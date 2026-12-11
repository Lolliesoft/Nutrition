using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;
using System.Globalization;

internal static class MobileHealthRecordChecks
{
    internal const string RemoveFastingDates = "ALTER TABLE fasting_timer DROP COLUMN repeat_daily; ALTER TABLE fasting_timer DROP COLUMN start_day;";
    internal const string RemoveLabMetadata = "ALTER TABLE lab_results DROP COLUMN decimal_separator; ALTER TABLE lab_results DROP COLUMN reported_critical;";
    internal const string RemoveHealthRecordTables = RemoveFastingDates +
        "DROP TABLE health_documents; DROP TABLE medication_changes; DROP TABLE problem_foods; DROP TABLE lab_results;";

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-health-records-");
        try
        {
            var day = new DateOnly(2026, 12, 8);
            string path = Path.Combine(folder.FullName, "legacy.sqlite");
            var diary = new DiaryStore(path);
            var food = new DiaryEntry(0, day, "Breakfast", "QA rye toast", null, null, new(90, 2, 14, 3));
            diary.Save(food);
            using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = RemoveHealthRecordTables + "PRAGMA user_version = 13;";
                command.ExecuteNonQuery();
            }
            using var legacyArchive = new MemoryStream();
            using (var snapshot = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                DiaryBackupArchive.WriteAndroid(snapshot, legacyArchive, DateTimeOffset.UnixEpoch);
            legacyArchive.Position = 0;
            using var oldBackup = DiaryStore.PrepareAndroidBackup(legacyArchive, folder.FullName);
            Require(oldBackup.SchemaVersion == 13 && oldBackup.Summary is { LabResults: 0, ProblemFoods: 0 }
                && diary.ReadLabResults().Count == 0 && diary.ReadProblemFoods().Count == 0 && diary.ReadDay(day).Count == 1,
                "A v13 diary and its backup upgrade with existing diary data.");

            var input = new HealthLabResult(0, day, "  QA reading ", "<0.50", " mmol/L ", "0.4–1.0", " QA Lab ");
            long id = diary.SaveLabResult(input);
            var original = diary.ReadLabResults().Single();
            Require(original == new HealthLabResult(id, day, "QA reading", "<0.50", "mmol/L", "0.4–1.0", "QA Lab"),
                "Lab results preserve qualified values, units, reported ranges, dates, and sources.");
            Reject<ArgumentException>(() => diary.SaveLabResult(input with { Test = " " }));
            diary.SaveLabResult(original with { Result = "0.62" }, original);
            Reject<InvalidOperationException>(() => diary.SaveLabResult(original with { Result = "0.68" }, original));
            var changed = diary.ReadLabResults().Single();
            Require(changed.Id == id && changed.Result == "0.62", "A stale lab edit leaves the current saved result intact.");
            long deletedId = diary.SaveLabResult(input with { Result = "Not detected", Unit = "" });
            var deleted = diary.ReadLabResults().First();
            Require(deleted.Id == deletedId && deleted.ReportedValue == "Not detected", "Qualitative results can use a blank reported unit.");
            diary.DeleteLabResult(deleted);

            string key = ProblemFood.KeyFor(food)!;
            Require(ProblemFood.KeyFor(food with { Name = " qa RYE toast " }) == key
                && ProblemFood.KeyFor(food with { FoodId = 123 }) != key, "Problem foods use a distinct identity for known catalog foods.");
            diary.SetProblemFood(new(key, food.Name), marked: true);
            diary.SetProblemFood(new(key, food.Name), marked: true);
            Require(diary.ReadProblemFoods().Count == 1 && diary.ReadFoodFavorites().Count == 0
                && diary.ReadDailyOverview(day, day).Food.Meals.SelectMany(meal => meal).Single().IsProblemFood,
                "The saved problem food appears in the dashboard and stays separate from Favorites.");

            using var archive = new MemoryStream();
            diary.ExportBackup(archive, folder.FullName, DateTimeOffset.UnixEpoch);
            archive.Position = 0;
            using var backup = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(backup, folder.FullName, saveRecovery: null);
            Require(backup.Summary is { LabResults: 1, ProblemFoods: 1 } && restored.ReadLabResults().Single() == changed
                && restored.IsProblemFood(key) && restored.SaveLabResult(input) > deletedId,
                "The Android backup preserves lab values, problem foods and the next lab record ID.");
            restored.SetProblemFood(new(key, food.Name), marked: false);
            Require(!restored.IsProblemFood(key), "A food can be unmarked from the Problem Foods list.");
            restored.RestoreAndroidBackup(oldBackup, folder.FullName, saveRecovery: recovery => recovery.CopyTo(Stream.Null));
            Require(restored.ReadLabResults().Count == 0 && restored.ReadProblemFoods().Count == 0 && restored.ReadDay(day).Count == 1,
                "Replacing a diary with a v13 backup clears the newer lists and restores the prior diary.");

            CheckPanelsAndTrends(Path.Combine(folder.FullName, "lab-panels.sqlite"), day);
            CheckMedicationChanges(folder.FullName, day);
            CheckHealthDocuments(folder.FullName, day);
            CheckLabReport(day);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
        Console.WriteLine("Android Health Records and Problem Foods passed for migration, editing, diary flags, backup and restore.");
        Console.WriteLine("Android lab panels and trends passed for atomic saving, reported units, date ranges, and qualified results.");
        Console.WriteLine("Android medication changes passed for upgrade, editing, dated lab markers, and backup restore.");
        Console.WriteLine("Android health documents passed for upgrade, file limits, editing, byte-for-byte export, and backup restore.");
        Console.WriteLine("Android lab report passed for date and test filters, faithful lab values, and optional medication changes.");
    }

    private static void CheckLabReport(DateOnly day)
    {
        var result = new HealthLabResult(1, day, "Ferritin", "<0.5", "µg/L", "30–300", "QA laboratory");
        HealthLabResult[] results =
        [
            result, result with { Id = 2, Day = day.AddDays(-1), Test = "ferritin", Result = "Not detected", Unit = "" },
            result with { Id = 3, Test = "ALT" }, result with { Id = 4, Day = day.AddDays(1) }
        ];
        MedicationChange[] changes =
        [
            new(1, day, "QA medicine", MedicationChangeKind.Stopped, "QA stop note"),
            new(2, day.AddDays(-2), "Outside date range", MedicationChangeKind.Started, "")
        ];
        var selection = new HashSet<string>(["Ferritin"], StringComparer.OrdinalIgnoreCase);
        var report = HealthLabReport.Create(day.AddDays(-1), day, selection, false, results, changes);
        Require(report.Results.SequenceEqual(results.Take(2)) && report.Results[0].ReportedValue == "<0.5 µg/L"
            && report.Results[0].ReferenceRange == "30–300" && report.Changes.Count == 0 && !report.IncludeMedicationChanges,
            "The lab report respects inclusive dates and case-insensitive test choices while retaining original data.");
        var withChanges = HealthLabReport.Create(day.AddDays(-1), day, selection, true, results, changes);
        Require(withChanges.Changes.Single() == changes[0] && withChanges.Results.SequenceEqual(report.Results),
            "Including medication changes is explicit and respects the same dates.");
        Reject<ArgumentException>(() => HealthLabReport.Create(day, day.AddDays(-1), selection, false, results, changes));
    }
    private static void CheckHealthDocuments(string root, DateOnly day)
    {
        string path = Path.Combine(root, "health-documents.sqlite");
        var diary = new DiaryStore(path);
        diary.SaveLabResult(new(0, day, "Sample lab test", "1.2", "U/L", "1–2", "QA lab"));
        diary.SaveMedicationChange(new(0, day, "QA medication", MedicationChangeKind.Started, "QA note"));
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = RemoveFastingDates + RemoveLabMetadata + "DROP TABLE health_documents; PRAGMA user_version = 15;";
            command.ExecuteNonQuery();
        }
        using var oldArchive = new MemoryStream();
        using (var snapshot = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            DiaryBackupArchive.WriteAndroid(snapshot, oldArchive, DateTimeOffset.UnixEpoch);
        oldArchive.Position = 0;
        using var oldBackup = DiaryStore.PrepareAndroidBackup(oldArchive, root);
        Require(oldBackup.SchemaVersion == 15 && oldBackup.Summary is { LabResults: 1, MedicationChanges: 1, HealthDocuments: 0 }
            && diary.ReadHealthDocuments().Count == 0 && diary.ReadHealthRecords() is { Results.Count: 1, Changes.Count: 1 },
            "Adding Documents upgrades a v15 diary and preserves its existing health history.");

        byte[] sample = [0, 42, 255, 13, 10];
        using var source = new MemoryStream(sample);
        long id = diary.AddHealthDocument(day, "  Lab report  ", "some/../lab:test.pdf", "Application/PDF; version=1.7", source, root);
        var original = diary.ReadHealthDocuments().Single();
        Require(original == new HealthDocument(id, day, "Lab report", "lab_test.pdf", "application/pdf", sample.Length),
            "A stored attachment keeps its title, date, safe file name, MIME type, and file size.");
        diary.UpdateHealthDocument(original, day.AddDays(-1), "Updated lab report");
        Reject<InvalidOperationException>(() => diary.DeleteHealthDocument(original));
        Reject<InvalidOperationException>(() => diary.UpdateHealthDocument(original, day, "Stale title"));
        var saved = diary.ReadHealthDocuments().Single();
        using var exported = new MemoryStream();
        diary.CopyHealthDocument(saved, exported);
        Require(saved == original with { Day = day.AddDays(-1), Title = "Updated lab report" }
            && exported.ToArray().SequenceEqual(sample), "Metadata changes preserve the exact file contents.");

        Reject<InvalidDataException>(() => diary.AddHealthDocument(day, "Empty file", "empty.pdf", null, Stream.Null, root));
        using (var oversized = new FileStream(Path.Combine(root, "oversized.pdf"), FileMode.CreateNew, FileAccess.ReadWrite,
                   FileShare.None, 4096, FileOptions.DeleteOnClose))
        {
            oversized.SetLength(HealthDocument.MaxBytes + 1);
            oversized.Position = 0;
            Reject<InvalidDataException>(() => diary.AddHealthDocument(day, "Oversized file", "oversized.pdf", null, oversized, root));
        }
        Require(diary.ReadHealthDocuments().Single() == saved && !Directory.EnumerateFiles(root, "health-document-*.tmp").Any(),
            "An empty or oversized file leaves no attachment record or temporary copy.");

        source.Position = 0;
        long removedId = diary.AddHealthDocument(day, "Remove this file", "removed.pdf", null, source, root);
        diary.DeleteHealthDocument(diary.ReadHealthDocuments().Single(row => row.Id == removedId));
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, root, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, root);
        var restored = new DiaryStore(Path.Combine(root, "health-documents-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, root, saveRecovery: null);
        var restoredDocument = restored.ReadHealthDocuments().Single();
        using var restoredFile = new MemoryStream();
        restored.CopyHealthDocument(restoredDocument, restoredFile);
        Require(backup.Summary is { LabResults: 1, MedicationChanges: 1, HealthDocuments: 1 } && restoredDocument == saved
            && restoredFile.ToArray().SequenceEqual(sample), "A v16 backup restores the file and its metadata alongside existing health history.");
        source.Position = 0;
        Require(restored.AddHealthDocument(day, "Next file", "next.pdf", null, source, root) > removedId,
            "A restored diary retains the next attachment ID.");

        var documentsOnly = new DiaryStore(Path.Combine(root, "documents-only.sqlite"));
        source.Position = 0;
        documentsOnly.AddHealthDocument(day, "Report", "report.pdf", null, source, root);
        Reject<InvalidDataException>(() => documentsOnly.RestoreAndroidBackup(oldBackup, root, saveRecovery: null));
        documentsOnly.RestoreAndroidBackup(oldBackup, root, saveRecovery: recovery => recovery.CopyTo(Stream.Null));
        Require(documentsOnly.ReadHealthDocuments().Count == 0 && documentsOnly.ReadHealthRecords() is { Results.Count: 1, Changes.Count: 1 },
            "A documents-only diary requires a recovery copy before restoring a v15 backup.");
    }

    private static void CheckMedicationChanges(string root, DateOnly day)
    {
        string path = Path.Combine(root, "medication-changes.sqlite");
        var diary = new DiaryStore(path);
        var first = day.AddDays(-3);
        var reading = new HealthLabResult(0, first, "Sample lab test", "1.2", "U/L", "1–2", "QA lab");
        diary.SaveLabResult(reading);
        diary.SaveLabResult(reading with { Day = day, Result = "1.3" });
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = RemoveFastingDates + RemoveLabMetadata +
                "DROP TABLE health_documents; DROP TABLE medication_changes; PRAGMA user_version = 14;";
            command.ExecuteNonQuery();
        }
        using var previousArchive = new MemoryStream();
        using (var snapshot = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            DiaryBackupArchive.WriteAndroid(snapshot, previousArchive, DateTimeOffset.UnixEpoch);
        previousArchive.Position = 0;
        using var previous = DiaryStore.PrepareAndroidBackup(previousArchive, root);
        var upgraded = diary.ReadHealthRecords();
        Require(previous.SchemaVersion == 14 && previous.Summary is { LabResults: 2, MedicationChanges: 0 }
            && upgraded.Results.Count == 2 && upgraded.Changes.Count == 0,
            "A v14 diary and its archive keep lab results when medication history is added.");

        var sample = new MedicationChange(0, first, "  QA sample  ", MedicationChangeKind.Started, "  Initial note  ");
        long id = diary.SaveMedicationChange(sample);
        var original = diary.ReadMedicationChanges().Single();
        Require(original == sample with { Id = id, Name = "QA sample", Notes = "Initial note" },
            "A medication change keeps the entered name, date, type, and note.");
        Reject<ArgumentException>(() => diary.SaveMedicationChange(sample with { Kind = (MedicationChangeKind)8 }));
        diary.SaveMedicationChange(original with { Notes = "Corrected note" }, original);
        Reject<InvalidOperationException>(() => diary.SaveMedicationChange(original with { Notes = "Stale edit" }, original));
        Reject<InvalidOperationException>(() => diary.DeleteMedicationChange(original));
        diary.SaveMedicationChange(sample with { Day = first.AddDays(1), Kind = MedicationChangeKind.DoseChanged, Notes = "Dose note" });
        diary.SaveMedicationChange(sample with { Day = first.AddDays(1), Kind = MedicationChangeKind.Stopped, Notes = "" });
        diary.SaveMedicationChange(sample with { Day = day.AddDays(1) });
        long deleted = diary.SaveMedicationChange(sample with { Day = day, Name = "Removed test entry" });
        diary.DeleteMedicationChange(diary.ReadMedicationChanges().Single(row => row.Id == deleted));

        var saved = diary.ReadHealthRecords();
        var markers = MedicationChangeDay.InRange(saved.Changes, first, day);
        Require(markers.Select(item => item.Day).SequenceEqual(new[] { first, first.AddDays(1) })
            && markers[0].Changes.Single().Notes == "Corrected note" && markers[1].Changes.Length == 2
            && MedicationChangeDay.InRange(saved.Changes, first.AddDays(1), first.AddDays(1)).Single().Changes.Length == 2,
            "Chart markers include changes between lab readings, group the same date, and follow the selected dates.");

        using var archive = new MemoryStream();
        diary.ExportBackup(archive, root, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, root);
        var restored = new DiaryStore(Path.Combine(root, "medication-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, root, saveRecovery: null);
        var restoredRecords = restored.ReadHealthRecords();
        Require(backup.Summary is { LabResults: 2, MedicationChanges: 4 }
            && restoredRecords.Changes.SequenceEqual(saved.Changes) && restoredRecords.Results.SequenceEqual(saved.Results)
            && restored.SaveMedicationChange(sample) > deleted,
            "Backups retain medication changes, lab history, and the next medication change ID.");

        var medicationOnly = new DiaryStore(Path.Combine(root, "medication-only.sqlite"));
        medicationOnly.SaveMedicationChange(sample);
        Reject<InvalidDataException>(() => medicationOnly.RestoreAndroidBackup(previous, root, saveRecovery: null));
        restored.RestoreAndroidBackup(previous, root, saveRecovery: recovery => recovery.CopyTo(Stream.Null));
        var olderRecords = restored.ReadHealthRecords();
        Require(olderRecords.Changes.Count == 0 && olderRecords.Results.SequenceEqual(saved.Results),
            "A medication-only diary requires recovery, and restoring a v14 backup clears the newer history.");
    }

    private static void CheckPanelsAndTrends(string path, DateOnly day)
    {
        var diary = new DiaryStore(path);
        var start = day.AddDays(-5);
        var baseline = new HealthLabResult(0, start, "ALT", "21.5", "U/L", "10–40", "First lab");
        var latest = baseline with { Day = day, Test = "alt", Result = "25", ReferenceRange = "12–42", Source = "Second lab" };
        var additional = latest with { Result = "23.4" };
        var qualified = latest with { Result = "<5" };
        var blankUnit = latest with { Unit = "", Result = "20" };
        var otherUnit = latest with { Unit = "IU/L" };
        var qualitative = latest with { Result = "Not detected" };
        var otherTest = latest with { Test = "TSH", Result = "0,75", Unit = "mIU/L" };
        diary.SaveLabPanel([baseline, latest, additional, qualified, blankUnit, otherUnit, qualitative, otherTest]);
        var saved = diary.ReadLabResults();
        Require(saved.Count == 8 && saved.Select(row => row.Id).Distinct().Count() == 8,
            "A saved panel preserves all entered results as individually editable records.");

        var groups = LabSeries.Group(saved);
        var alt = groups.Single(group => group.Key == LabSeriesKey.For(baseline));
        var full = alt.InRange(start, day, CultureInfo.GetCultureInfo("en-CA"));
        var sameDay = alt.InRange(day, day, CultureInfo.InvariantCulture);
        Require(groups.Length == 4 && full.Results.Count == 5 && full.Readings.Count == 3
            && sameDay.Results.Count == 4 && sameDay.Readings.Select(point => point.Value).SequenceEqual([23.4, 25])
            && full.Results.Select(result => result.ReferenceRange).Distinct().Count() == 2
            && full.Results.Any(result => result.Result == "<5"),
            "Trends group by test and exact unit, filter by inclusive date, and preserve qualitative results and reported ranges in history.");
        Require(groups.Single(group => group.Key == LabSeriesKey.For(blankUnit)).InRange(start, day, CultureInfo.InvariantCulture)
                is { Readings.Count: 0, Results.Count: 1 }
            && groups.Single(group => group.Key == LabSeriesKey.For(otherTest)).InRange(start, day, CultureInfo.GetCultureInfo("fr-CA"))
                .Readings.Single().Value == 0.75,
            "Missing units stay in the history, and numeric readings respect the decimal convention.");

        Reject<ArgumentException>(() => diary.SaveLabPanel([baseline, latest with { Result = " " }]));
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TRIGGER reject_sample_lab BEFORE INSERT ON lab_results
                WHEN NEW.test_name = 'Rejected test' BEGIN SELECT RAISE(ABORT, 'Test write failure'); END;
                """;
            command.ExecuteNonQuery();
        }
        Reject<SqliteException>(() => diary.SaveLabPanel([baseline, latest with { Test = "Rejected test" }]));
        Require(diary.ReadLabResults().SequenceEqual(saved), "A bad field or a failed insert never leaves a partially saved panel.");
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
