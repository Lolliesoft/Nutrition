using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileBiometricChecks
{
    private static void Check(bool value, string what)
    {
        if (!value) throw new InvalidOperationException("Biometrics · " + what);
    }

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-bio-");
        try
        {
            var file = Path.Combine(folder.FullName, "data.sqlite");
            var store = new DiaryStore(file);
            var day = new DateOnly(2026, 12, 16);
            var first = new BiometricReading(0, BioMetric.Pressure, day, 465, 122, "mmHg", 78, 68, "Seated", "Morning");
            Check(store.ReadBiometrics(day).Pins.SequenceEqual(Measurement.Defaults) && !store.HasBackupData(), "empty defaults");
            store.SaveWeight(new(day, 174, WeightUnit.Pounds));
            void Sql(string sql)
            {
                using var db = new SqliteConnection($"Data Source={file}");
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
            Sql("DROP TABLE biometric_readings; DROP TABLE biometric_favorites; PRAGMA user_version=35;");
            Check(store.ReadBiometrics(day).For(BioMetric.Weight).Single().Value == 174, "upgrade and reuse check-in");
            Check(!store.TrySaveBiometric(null, first with { Diastolic = null }) &&
                !store.TrySaveBiometric(null, first with { Value = double.NaN }) &&
                !store.TrySaveBiometric(null, first with { Pulse = -1 }) &&
                !store.TrySaveBiometric(null, first with { Minute = 1440 }) &&
                !store.TrySaveBiometric(null, first with { Unit = "lb" }) &&
                !store.TrySaveBiometric(null, first with { Metric = BioMetric.Weight }) &&
                !store.TrySaveBiometric(null, first with { Note = new string('x', 501) }), "validation");
            Check(BiometricReading.TryNumber("5.25", out var amount) && amount == 5.25 &&
                !BiometricReading.TryNumber("1,999", out _) && !BiometricReading.TryNumber("1.008", out _), "number entry");
            var glucose = new BiometricReading(0, BioMetric.Glucose, day.AddDays(-2), 630, 5.4, "mmol/L", Context: "Fasting");
            Check(store.TrySaveBiometric(null, first) && store.TrySaveBiometric(null, first with { Value = 120 }) &&
                store.TrySaveBiometric(null, glucose) &&
                store.TrySaveBiometric(null, glucose with { Day = day, Unit = "mg/dL", Value = 96 }), "multiple readings");
            var readings = store.ReadBiometrics(day);
            var latest = readings.For(BioMetric.Pressure).First();
            Check(readings.Daily(BioMetric.Pressure, "mmHg").Single().Value == 120 &&
                readings.Daily(BioMetric.Glucose, "mmol/L").Single().Value == 5.4 &&
                readings.Daily(BioMetric.Glucose, "mg/dL").Single().Value == 96 && store.ReadHealthDays(day).Contains(glucose.Day),
                "same-minute tie, units, calendar");
            var edited = latest with { Minute = 870, Note = "Updated" };
            Check(store.TrySaveBiometric(latest, edited) && !store.TrySaveBiometric(latest, null) &&
                !store.TrySaveBiometric(latest, edited), "stale changes");
            BioMetric[] pins = [BioMetric.Glucose, BioMetric.Sleep, BioMetric.Weight];
            store.SaveBiometricFavorites(pins);
            Check(!Measurement.ValidPins([BioMetric.Weight, BioMetric.Weight, BioMetric.HeartRate]) &&
                store.ReadHealthOverview(day).Biometrics!.Pins.SequenceEqual(pins), "three distinct favorites");
            using var archive = new MemoryStream();
            store.ExportBackup(archive, folder.FullName, DateTimeOffset.Now);
            archive.Position = 0;
            using var prepared = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(prepared, folder.FullName, null);
            var restoredHistory = restored.ReadBiometrics(day);
            Check(prepared.Summary.BiometricReadings == 4 && restoredHistory.Pins.SequenceEqual(pins) &&
                restoredHistory.Readings.SequenceEqual(store.ReadBiometrics(day).Readings), "round trip");
            Check(restored.TrySaveBiometric(edited, null) && restored.ReadBiometrics(day).For(BioMetric.Pressure).Single().Value == 122 &&
                restored.ReadDay(day).Count == 0, "delete one reading");
            CheckComparison(store, day);
            Sql("UPDATE biometric_readings SET unit='wrong';");
            using var invalid = new MemoryStream();
            store.ExportBackup(invalid, folder.FullName, DateTimeOffset.Now);
            invalid.Position = 0;
            try
            {
                using var bad = DiaryStore.PrepareAndroidBackup(invalid, folder.FullName);
                throw new InvalidOperationException("Accepted an invalid biometric backup.");
            }
            catch (InvalidDataException) { }
            Console.WriteLine("Android biometrics passed for schema 35 upgrade, validation, favorites, check-ins, edits, history and backup.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }

    private static void CheckComparison(DiaryStore diary, DateOnly day)
    {
        var yesterday = day.AddDays(-1);
        DiaryEntry Food(DateOnly date, double? sodium) => new(0, date, "Breakfast", "Oats", 50, null,
            new Nutrition(150, 5, 25, 4) { Details = new NutritionDetails { Sodium = sodium } });
        diary.Save(Food(day, 25));
        diary.Save(Food(day, null));
        diary.Save(Food(day, 800), EntryDestination.Draft);
        diary.Save(Food(yesterday, 0));
        diary.SaveWater(new(0, day, 350, 425));
        foreach (int days in new[] { 7, 30, 90 })
        {
            var report = diary.ReadBiometricComparison(day, days);
            var sodium = report.Compare(DiaryMeasure.Options.Single(m => m.Name == "Sodium"));
            Check(sodium.Length == days && sodium[^1].Day == day && sodium[^1].Bar == null &&
                sodium[^1].Total is { KnownEntries: 1, EntryCount: 2, KnownTotal: 25 } &&
                sodium[^2].Bar == 0 && sodium[^3].Bar == null, "unknown, partial, zero and missing days");
            Check(report.Compare(DiaryMeasure.Options.Single(m => m.Name == "Carbs"))[^1].Bar == 50 &&
                report.Compare(DiaryMeasure.Options.Single(m => m.Name == "Water"))[^1].Bar == 350,
                "exclude drafts from diary totals and include water");
            var first = report.History.First;
            Check(BiometricComparison.DayAt(first, day, -1) == first &&
                BiometricComparison.DayAt(first, day, 1.1) == day &&
                BiometricComparison.DayAt(first, day, 1 - 1.0 / (days - 1)) == yesterday, "calendar selection");
        }
        Check(diary.ReadBiometricComparison(DateOnly.MinValue, 90).History.First == DateOnly.MinValue, "earliest day");
        Console.WriteLine("Biometric comparisons passed for all ranges, calendar selection, unit-safe series and partial diary totals.");
    }
}
