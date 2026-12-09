using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal enum MedicationChangeKind { Started = 0, Stopped = 1, DoseChanged = 2 }

internal sealed record MedicationChange(long Id, DateOnly Day, string Name, MedicationChangeKind Kind, string Notes)
{
    public string Details => $"{KindLabel(Kind)} · {Day:d}";
    public bool HasNotes => Notes.Length != 0;
    public string EditDescription => $"Edit medication change for {Name}, {Day:d}";

    internal bool HasValidFields => !string.IsNullOrWhiteSpace(Name) && Name.Length <= SavedMedication.MaxNameLength
        && Kind is MedicationChangeKind.Started or MedicationChangeKind.Stopped or MedicationChangeKind.DoseChanged
        && Notes.Length <= DiaryStore.MaxNoteLength;

    internal static string KindLabel(MedicationChangeKind kind) => kind switch
    {
        MedicationChangeKind.Started => "Started",
        MedicationChangeKind.Stopped => "Stopped",
        MedicationChangeKind.DoseChanged => "Dose changed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

internal sealed partial class DiaryStore
{
    private const string MedicationChangesTable = "medication_changes";
    private const string MedicationChangeColumns = "id, day, name, kind, notes";
    private const string UnchangedMedicationChange = """
        id = $id AND day = $oldDay AND name = $oldName AND kind = $oldKind AND notes = $oldNotes
        """;

    private static void CreateMedicationChanges(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {MedicationChangesTable} (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL,
                name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND {SavedMedication.MaxNameLength}),
                kind INTEGER NOT NULL CHECK (kind IN (0, 1, 2)),
                notes TEXT NOT NULL CHECK(length(notes) <= {MaxNoteLength})
            );
            CREATE INDEX medication_changes_day ON {MedicationChangesTable}(day);
            """;
        command.ExecuteNonQuery();
    }

    internal (IReadOnlyList<HealthLabResult> Results, IReadOnlyList<MedicationChange> Changes) ReadHealthRecords()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return (ReadLabResults(command), ReadMedicationChanges(command));
    }

    internal IReadOnlyList<MedicationChange> ReadMedicationChanges()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadMedicationChanges(command);
    }

    private static List<MedicationChange> ReadMedicationChanges(SqliteCommand command)
    {
        command.CommandText = $"SELECT {MedicationChangeColumns} FROM main.{MedicationChangesTable} ORDER BY day DESC, id DESC;";
        using var rows = command.ExecuteReader();
        var changes = new List<MedicationChange>();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not long id || id <= 0 || rows.GetValue(1) is not string day ||
                rows.GetValue(2) is not string name || rows.GetValue(3) is not (long and >= 0 and <= 2) ||
                rows.GetValue(4) is not string notes)
                throw new InvalidDataException("The diary contains an unreadable medication change.");
            var change = new MedicationChange(id, ReadDayKey(day), name, (MedicationChangeKind)rows.GetInt32(3), notes);
            if (!change.HasValidFields)
                throw new InvalidDataException("The diary contains an unreadable medication change.");
            changes.Add(change);
        }
        return changes;
    }

    internal long SaveMedicationChange(MedicationChange change, MedicationChange? original = null)
    {
        var clean = change with { Name = change.Name.Trim(), Notes = change.Notes.Trim() };
        if (clean.Id != (original?.Id ?? 0) || !clean.HasValidFields)
            throw new ArgumentException("Enter a medication name and choose what changed.");

        using var db = Open();
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$day", DayKey(clean.Day));
        command.Parameters.AddWithValue("$name", clean.Name);
        command.Parameters.AddWithValue("$kind", (int)clean.Kind);
        command.Parameters.AddWithValue("$notes", clean.Notes);
        if (original is null)
        {
            command.CommandText = $"""
                INSERT INTO {MedicationChangesTable} (day, name, kind, notes)
                VALUES ($day, $name, $kind, $notes) RETURNING id;
                """;
            return (long)command.ExecuteScalar()!;
        }

        BindPreviousMedicationChange(command, original);
        command.CommandText = $"""
            UPDATE {MedicationChangesTable} SET day = $day, name = $name, kind = $kind, notes = $notes
            WHERE {UnchangedMedicationChange};
            """;
        EnsureMedicationChangeUpdated(command);
        return original.Id;
    }

    internal void DeleteMedicationChange(MedicationChange original)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        BindPreviousMedicationChange(command, original);
        command.CommandText = $"DELETE FROM {MedicationChangesTable} WHERE {UnchangedMedicationChange};";
        EnsureMedicationChangeUpdated(command);
    }

    private static void BindPreviousMedicationChange(SqliteCommand command, MedicationChange original)
    {
        command.Parameters.AddWithValue("$id", original.Id);
        command.Parameters.AddWithValue("$oldDay", DayKey(original.Day));
        command.Parameters.AddWithValue("$oldName", original.Name);
        command.Parameters.AddWithValue("$oldKind", (int)original.Kind);
        command.Parameters.AddWithValue("$oldNotes", original.Notes);
    }

    private static void EnsureMedicationChangeUpdated(SqliteCommand command)
    {
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("This medication change was edited or removed. Reopen it to see the latest record.");
    }
}
