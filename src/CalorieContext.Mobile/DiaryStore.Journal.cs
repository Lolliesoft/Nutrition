using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal const int MaxNoteLength = DiaryNoteTransfer.MaxLength;
    private const string NotesTable = "day_notes";
    private const string NoteClearsTable = "day_note_clears";
    private const string MedicationTable = "saved_medications";
    private const string MedicationLogTable = "medication_log";
    private const string NoteColumns = "day, note";
    private const string MedicationColumns = "id, name, amount";
    private const string MedicationLogColumns = "id, medication_id, day, name, amount, minute_taken";

    private static void CreateJournalTables(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {NotesTable} (
                day TEXT PRIMARY KEY NOT NULL,
                note TEXT NOT NULL CHECK(length(note) BETWEEN 1 AND {MaxNoteLength})
            );
            CREATE TABLE {MedicationTable} (
                id TEXT PRIMARY KEY NOT NULL,
                name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND {SavedMedication.MaxNameLength}),
                amount TEXT CHECK(length(amount) <= {SavedMedication.MaxAmountLength})
            );
            CREATE TABLE {MedicationLogTable} (
                id TEXT PRIMARY KEY NOT NULL,
                medication_id TEXT NOT NULL,
                day TEXT NOT NULL,
                name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND {SavedMedication.MaxNameLength}),
                amount TEXT CHECK(length(amount) <= {SavedMedication.MaxAmountLength}),
                minute_taken INTEGER CHECK(minute_taken IS NULL OR (typeof(minute_taken) = 'integer' AND minute_taken BETWEEN 0 AND 1439))
            );
            CREATE INDEX medication_log_day ON {MedicationLogTable} (day, minute_taken, id);
            """;
        command.ExecuteNonQuery();
    }

    private static string? ReadDiaryNote(SqliteConnection db, SqliteTransaction transaction, DateOnly day)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT note FROM {NotesTable} WHERE day = $day;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        return command.ExecuteScalar() as string;
    }

    private static void CreateNoteClearsTable(SqliteCommand command)
    {
        command.CommandText = $"CREATE TABLE IF NOT EXISTS {NoteClearsTable} (day TEXT NOT NULL PRIMARY KEY);";
        command.ExecuteNonQuery();
    }

    internal void SaveDiaryNote(DateOnly day, string? note)
    {
        if (note?.Length > MaxNoteLength)
            throw new ArgumentOutOfRangeException(nameof(note));
        using var db = Open();
        using var transaction = db.BeginTransaction();
        WriteDiaryNote(db, transaction, day, DiaryNoteTransfer.Normalize(note), recordClear: false);
        transaction.Commit();
    }

    private static void WriteDiaryNote(SqliteConnection db, SqliteTransaction transaction, DateOnly day, string note, bool recordClear)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$day", DayKey(day));
        if (note.Length == 0)
        {
            command.CommandText = $"DELETE FROM {NotesTable} WHERE day = $day;";
            // An explicitly cleared note can be sent back to the other diary.
            if (command.ExecuteNonQuery() == 0 && !recordClear)
                return;
            command.CommandText = $"INSERT INTO {NoteClearsTable} (day) VALUES ($day) ON CONFLICT(day) DO NOTHING;";
        }
        else
        {
            command.CommandText = $"""
                INSERT INTO {NotesTable} (day, note) VALUES ($day, $note)
                ON CONFLICT (day) DO UPDATE SET note = excluded.note;
                DELETE FROM {NoteClearsTable} WHERE day = $day;
                """;
            command.Parameters.AddWithValue("$note", note);
        }
        command.ExecuteNonQuery();
    }

    private static DiaryTransferNote[] ReadNoteTransfer(SqliteConnection db, SqliteTransaction transaction, DateOnly first, DateOnly last)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT day, note FROM {NotesTable} WHERE day BETWEEN $first AND $last
            UNION ALL
            SELECT day, '' FROM {NoteClearsTable} WHERE day BETWEEN $first AND $last
            ORDER BY day;
            """;
        BindDateRange(command, first, last);
        using var rows = command.ExecuteReader();
        var notes = new List<DiaryTransferNote>();
        while (rows.Read())
            notes.Add(new(ReadDayKey(rows.GetString(0)), DiaryNoteTransfer.Normalize(rows.GetString(1))));
        return notes.ToArray();
    }

    private static DiaryNoteChange[] PlanNoteImport(SqliteConnection db, SqliteTransaction transaction,
        IReadOnlyList<DiaryTransferNote> incoming)
    {
        if (incoming.Count == 0)
            return [];
        var local = ReadNoteTransfer(db, transaction, incoming.Min(note => note.Day), incoming.Max(note => note.Day))
            .ToDictionary(note => note.Day, note => note.Text);
        return DiaryNoteTransfer.Compare(incoming, local);
    }

    internal IReadOnlyList<SavedMedication> ReadSavedMedications()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT {MedicationColumns} FROM {MedicationTable} ORDER BY name COLLATE NOCASE, id;";
        using var rows = command.ExecuteReader();
        var items = new List<SavedMedication>();
        while (rows.Read())
            items.Add(new SavedMedication(ReadMedicationId(rows.GetString(0)), rows.GetString(1), OptionalText(rows, 2)));
        return items;
    }

    private static IReadOnlyList<MedicationLog> ReadMedicationLogs(SqliteConnection db, SqliteTransaction transaction, DateOnly day)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {MedicationLogColumns} FROM {MedicationLogTable} WHERE day = $day ORDER BY minute_taken, id;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        using var rows = command.ExecuteReader();
        var logs = new List<MedicationLog>();
        while (rows.Read())
            logs.Add(new MedicationLog(ReadMedicationId(rows.GetString(0)), ReadMedicationId(rows.GetString(1)),
                day, rows.GetString(3), OptionalText(rows, 4), rows.IsDBNull(5) ? null
                    : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(rows.GetInt32(5)))));
        return logs;
    }

    internal void SaveMedication(SavedMedication item, bool editing) =>
        SaveMedicationCore(item, editing, null);

    private void SaveMedicationCore(SavedMedication item, bool editing, string? barcode)
    {
        if (item.Id == Guid.Empty || !SavedMedication.HasValidFields(item.Name, item.Amount))
            throw new ArgumentException("Enter a valid medication or supplement name and amount.", nameof(item));
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = editing ? $"UPDATE {MedicationTable} SET name = $name, amount = $amount WHERE id = $id;"
            : $"INSERT INTO {MedicationTable} ({MedicationColumns}) VALUES ($id, $name, $amount);";
        BindMedicationFields(command, item.Id, item.Name, item.Amount);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This saved item is no longer available.");
        if (barcode != null) WriteMedicationBarcode(db, transaction, item.Id, barcode);
        transaction.Commit();
    }

    internal void LogMedication(DateOnly day, Guid medication, Guid logId, TimeOnly? time)
    {
        if (medication == Guid.Empty || logId == Guid.Empty)
            throw new ArgumentException("Choose a saved medication or supplement to log.", nameof(medication));
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"""
            INSERT INTO {MedicationLogTable} ({MedicationLogColumns})
            SELECT $id, id, $day, name, amount, $time FROM {MedicationTable} WHERE id = $medication
            ON CONFLICT (id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", logId.ToString("N"));
        command.Parameters.AddWithValue("$medication", medication.ToString("N"));
        command.Parameters.AddWithValue("$day", DayKey(day));
        BindMedicationTime(command, time);
        if (command.ExecuteNonQuery() > 0)
            return;

        command.CommandText = $"SELECT 1 FROM {MedicationLogTable} WHERE id = $id AND medication_id = $medication AND day = $day;";
        if (command.ExecuteScalar() is null)
            throw new InvalidOperationException("This saved item is no longer available.");
    }

    internal void SaveMedicationLog(MedicationLog log)
    {
        if (log.Id == Guid.Empty || !SavedMedication.HasValidFields(log.Name, log.Amount))
            throw new ArgumentException("Enter a valid medication or supplement name and amount.", nameof(log));
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"""
            UPDATE {MedicationLogTable} SET name = $name, amount = $amount, minute_taken = $time WHERE id = $id AND day = $day;
            """;
        BindMedicationFields(command, log.Id, log.Name, log.Amount);
        command.Parameters.AddWithValue("$day", DayKey(log.Day));
        BindMedicationTime(command, log.TimeTaken);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This diary entry is no longer available.");
    }

    internal void DeleteMedication(Guid id) => DeleteMedicationRecord(id, null);

    internal void DeleteMedicationLog(MedicationLog log) => DeleteMedicationRecord(log.Id, log.Day);

    private void DeleteMedicationRecord(Guid id, DateOnly? day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        if (day is DateOnly date)
        {
            command.CommandText = $"DELETE FROM {MedicationLogTable} WHERE id = $id AND day = $day;";
            command.Parameters.AddWithValue("$day", DayKey(date));
        }
        else
            command.CommandText = $"DELETE FROM {MedicationTable} WHERE id = $id;";
        command.ExecuteNonQuery();
        if (day is null) WriteMedicationBarcode(db, transaction, id, null);
        transaction.Commit();
    }

    private static void BindMedicationFields(SqliteCommand command, Guid id, string name, string? amount)
    {
        command.Parameters.AddWithValue("$id", id.ToString("N"));
        command.Parameters.AddWithValue("$name", name.Trim());
        command.Parameters.AddWithValue("$amount", string.IsNullOrWhiteSpace(amount) ? DBNull.Value : amount.Trim());
    }

    private static void BindMedicationTime(SqliteCommand command, TimeOnly? time) =>
        command.Parameters.AddWithValue("$time", time is TimeOnly value ? value.Hour * 60 + value.Minute : DBNull.Value);

    private static string? OptionalText(SqliteDataReader rows, int index) => rows.IsDBNull(index) ? null : rows.GetString(index);

    private static Guid ReadMedicationId(string value) => Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty
        ? id : throw new InvalidDataException("The diary contains an unreadable medication or supplement identifier.");
}
