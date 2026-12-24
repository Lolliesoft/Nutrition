using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    // One confirmed package per saved item. The settings primary key protects the
    // normalized GTIN. Prefix the id to keep numeric-looking GUIDs as text in SQLite.
    private const string MedicationCodePrefix = "medication_barcode_";
    private static string MedicationCodeOwner(Guid id) => $"med:{id:N}";

    private static string MedicationCode(string barcode) => GlobalTradeItemNumber.Normalize(barcode)
        ?? throw new ArgumentException("Enter a valid UPC or EAN barcode.", nameof(barcode));

    internal SavedMedication? FindMedicationByBarcode(string barcode)
    {
        var code = MedicationCode(barcode);
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM settings WHERE key = $key;";
        command.Parameters.AddWithValue("$key", MedicationCodePrefix + code);
        var owner = command.ExecuteScalar();
        if (owner is null) return null;
        if (owner is not string { Length: 36 } text || !text.StartsWith("med:", StringComparison.Ordinal))
            throw new InvalidDataException("The saved barcode link is unreadable.");
        return ReadMedication(db, transaction, ReadMedicationId(text[4..]))
            ?? throw new InvalidDataException("The linked medication or supplement no longer exists.");
    }

    internal string? ReadMedicationBarcode(Guid medicationId)
    {
        using var db = Open();
        return ReadMedicationBarcode(db, null, medicationId);
    }

    private static string? ReadMedicationBarcode(SqliteConnection db, SqliteTransaction? transaction, Guid medicationId)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT key FROM settings WHERE key GLOB '{MedicationCodePrefix}*' AND value = $owner LIMIT 2;";
        command.Parameters.AddWithValue("$owner", MedicationCodeOwner(medicationId));
        using var rows = command.ExecuteReader();
        if (!rows.Read()) return null;
        var code = rows.GetString(0)[MedicationCodePrefix.Length..];
        if (GlobalTradeItemNumber.Normalize(code) != code || rows.Read())
            throw new InvalidDataException("The saved barcode link is invalid or repeated.");
        return code;
    }

    internal void SaveMedicationWithBarcode(SavedMedication medication, string barcode, bool editing) =>
        SaveMedicationCore(medication, editing, MedicationCode(barcode));

    internal void LinkMedicationBarcode(SavedMedication medication, string? barcode) =>
        LinkMedicationBarcode(medication, barcode, ReadMedicationBarcode(medication.Id));

    internal void LinkMedicationBarcode(SavedMedication medication, string? barcode, string? expectedPrevious)
    {
        var code = barcode is null ? null : MedicationCode(barcode);
        var previous = expectedPrevious is null ? null : MedicationCode(expectedPrevious);
        using var db = Open();
        using var transaction = db.BeginTransaction();
        if (ReadMedication(db, transaction, medication.Id) != medication ||
            ReadMedicationBarcode(db, transaction, medication.Id) != previous)
            throw new InvalidOperationException("This saved item changed. Select it again before linking a barcode.");
        WriteMedicationBarcode(db, transaction, medication.Id, code);
        transaction.Commit();
    }

    private static SavedMedication? ReadMedication(SqliteConnection db, SqliteTransaction transaction, Guid id)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT name, amount FROM {MedicationTable} WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        using var rows = command.ExecuteReader();
        return rows.Read() ? new(id, rows.GetString(0), OptionalText(rows, 1)) : null;
    }

    private static void WriteMedicationBarcode(SqliteConnection db, SqliteTransaction transaction, Guid id, string? code)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM settings WHERE key GLOB '{MedicationCodePrefix}*' AND value = $owner;";
        command.Parameters.AddWithValue("$owner", MedicationCodeOwner(id));
        command.ExecuteNonQuery();
        if (code is null) return;
        command.CommandText = "INSERT INTO settings(key,value) VALUES ($key,$owner) ON CONFLICT(key) DO NOTHING;";
        command.Parameters.AddWithValue("$key", MedicationCodePrefix + code);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("This barcode is already linked to another saved item.");
    }

    private static void ValidateMedicationBarcodes(SqliteCommand command, bool hasJournal)
    {
        command.CommandText = hasJournal
            ? $"""
                SELECT s.key, m.id FROM main.settings AS s
                LEFT JOIN main.{MedicationTable} AS m ON m.id = substr(s.value, 5) AND s.value = 'med:' || m.id
                WHERE s.key GLOB '{MedicationCodePrefix}*';
                """
            : $"SELECT key, NULL FROM main.settings WHERE key GLOB '{MedicationCodePrefix}*';";
        using var rows = command.ExecuteReader();
        var seen = new HashSet<Guid>();
        while (rows.Read())
        {
            var code = rows.GetString(0)[MedicationCodePrefix.Length..];
            if (code.Length != 14 || GlobalTradeItemNumber.Normalize(code) != code ||
                rows.GetValue(1) is not string id || !Guid.TryParseExact(id, "N", out var guid) ||
                guid == Guid.Empty || id != guid.ToString("N") || !seen.Add(guid))
                throw new InvalidDataException("The backup contains an invalid or repeated medication barcode link.");
        }
    }
}
