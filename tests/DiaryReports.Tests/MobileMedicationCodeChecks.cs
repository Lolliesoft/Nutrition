using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileMedicationCodeChecks
{
    private const string Upc = "036000291452";
    private const string Code = "00036000291452";
    private const string Other = "4006381333931";
    private static readonly DateOnly Day = new(2026, 12, 23);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("cc-medication-codes-");
        try
        {
            string path = Path.Combine(folder.FullName, "medications.sqlite");
            var store = new DiaryStore(path);
            var saved = new SavedMedication(Guid.NewGuid(), "Sample supplement", null);
            var second = new SavedMedication(Guid.NewGuid(), "Other saved item", "My usual amount");
            store.SaveMedication(saved, editing: false);
            store.SaveProduct(new(Upc, "Food label", "1 pack", new(140, 4, 20, 5)), editing: false);
            Require(store.FindMedicationByBarcode(Upc) is null && store.ReadMedicationBarcode(saved.Id) is null,
                "A saved food barcode cannot identify a medication or supplement.");
            using var unlinked = new MemoryStream();
            store.StageVerifiedBackup(unlinked, folder.FullName, DateTimeOffset.UtcNow);
            Reject<ArgumentException>(() => store.SaveMedicationWithBarcode(second, "036000291451", editing: false));
            Reject<ArgumentException>(() => store.LinkMedicationBarcode(saved, " "));
            store.LinkMedicationBarcode(saved, "0360-0029 1452");
            Require(store.ReadMedicationBarcode(saved.Id) == Code && store.FindMedicationByBarcode("0" + Upc) == saved &&
                store.FindMedicationByBarcode(Code) == saved && store.ReadDailyOverview(Day, Day).Medications.Count == 0,
                "UPC, EAN and GTIN forms share one link, without an inferred amount or a diary log.");

            Reject<InvalidOperationException>(() => store.SaveMedicationWithBarcode(second, Upc, editing: false));
            Require(store.ReadSavedMedications().Single() == saved, "A collision rolls back the new saved item.");
            store.SaveMedicationWithBarcode(second, Other, editing: false);
            Reject<InvalidOperationException>(() =>
                store.SaveMedicationWithBarcode(second with { Name = "Not saved" }, Code, editing: true));
            Reject<InvalidOperationException>(() => store.LinkMedicationBarcode(second, Upc));
            Require(store.FindMedicationByBarcode(Other) == second && store.FindMedicationByBarcode(Upc) == saved,
                "A collision rolls back the edit and both original links survive.");
            store.LogMedication(Day, saved.Id, Guid.NewGuid(), null);
            var edited = saved with { Name = "Renamed supplement", Amount = "User-entered amount" };
            store.SaveMedication(edited, editing: true);
            Reject<InvalidOperationException>(() => store.LinkMedicationBarcode(saved, "96385074"));
            Require(new DiaryStore(path).FindMedicationByBarcode(Upc) == edited, "Edits preserve links across reopen.");
            store.LinkMedicationBarcode(edited, "96385074", Upc);
            Reject<InvalidOperationException>(() => store.LinkMedicationBarcode(edited, null, Upc));
            Reject<InvalidOperationException>(() => store.LinkMedicationBarcode(edited, Code, null));
            Require(store.FindMedicationByBarcode(Upc) is null && store.FindMedicationByBarcode("96385074") == edited,
                "An older confirmation cannot unlink or overwrite a new code.");
            store.LinkMedicationBarcode(edited, null);
            Require(store.ReadMedicationBarcode(edited.Id) is null && store.FindMedicationByBarcode("96385074") is null,
                "Unlinking keeps the saved item.");
            store.SaveMedicationWithBarcode(edited, Code, editing: true);

            using var archive = new MemoryStream();
            store.StageVerifiedBackup(archive, folder.FullName, DateTimeOffset.UtcNow);
            using var preview = DiaryStore.PrepareAndroidBackup(archive, folder.FullName);
            var restored = new DiaryStore(Path.Combine(folder.FullName, "restored.sqlite"));
            restored.RestoreAndroidBackup(preview, folder.FullName, null);
            Require(restored.FindMedicationByBarcode(Upc) == edited && restored.FindMedicationByBarcode(Other) == second,
                "Full Android restore preserves confirmed links.");
            restored.LogMedication(Day, second.Id, Guid.NewGuid(), null);
            restored.DeleteMedicationLog(restored.ReadDailyOverview(Day, Day).Medications.Single(log => log.MedicationId == second.Id));
            Require(restored.FindMedicationByBarcode(Other) == second, "Deleting a diary log preserves the saved barcode.");
            restored.DeleteMedication(edited.Id);
            Require(restored.FindMedicationByBarcode(Upc) is null &&
                restored.ReadSavedProduct(Upc)?.Name == "Food label" &&
                restored.ReadDailyOverview(Day, Day).Medications.Single() is { Name: "Sample supplement", Amount: null },
                "Deleting a saved item releases its code, keeps the diary snapshot and leaves food labels unchanged.");
            restored.LinkMedicationBarcode(second, Code);
            using var older = DiaryStore.PrepareAndroidBackup(unlinked, folder.FullName);
            restored.RestoreAndroidBackup(older, folder.FullName, stream => stream.CopyTo(Stream.Null));
            Require(restored.ReadSavedMedications().Single() == saved && restored.FindMedicationByBarcode(Upc) is null,
                "An older backup restores without retaining newer links.");

            foreach (string corrupt in new[] { "medication_barcode_00000000000000", "medication_barcode_00000096385074" })
            {
                Inject(path, corrupt, $"med:{saved.Id:N}");
                CheckRejectedBackup();
            }
            Inject(path, "medication_barcode_00000096385074", $"med:{Guid.NewGuid():N}");
            CheckRejectedBackup();
            Console.WriteLine("Android local medication barcode links passed for normalization, collision rollback, edits, unlink, history and restore.");

            void CheckRejectedBackup()
            {
                using var invalid = new MemoryStream();
                Reject<InvalidDataException>(() => store.StageVerifiedBackup(invalid, folder.FullName, DateTimeOffset.UtcNow));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void Inject(string path, string key, string value)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            DELETE FROM settings WHERE key IN ('medication_barcode_00000000000000', 'medication_barcode_00000096385074');
            INSERT INTO settings(key, value) VALUES ($key, $value);
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
