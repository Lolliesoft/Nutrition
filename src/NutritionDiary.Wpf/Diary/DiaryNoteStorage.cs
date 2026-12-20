using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal static class DiaryNoteStorage
{
    internal static void EnsureTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS diary_notes (
                day TEXT NOT NULL PRIMARY KEY,
                note TEXT NOT NULL CHECK (typeof(note) = 'text' AND length(note) <= {DiaryNoteTransfer.MaxLength})
            );
            """;
        command.ExecuteNonQuery();
    }

    internal static string? ReadDay(SqliteConnection db, SqliteTransaction? transaction, string day)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT note FROM diary_notes WHERE day = $day;";
        command.Parameters.AddWithValue("$day", day);
        return command.ExecuteScalar() as string;
    }

    internal static DiaryTransferNote[] ReadRange(SqliteTransaction transaction, DateOnly start, DateOnly end)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT day, note FROM diary_notes WHERE day BETWEEN $first AND $last ORDER BY day;";
        command.Parameters.AddWithValue("$first", ReportRange.Key(start));
        command.Parameters.AddWithValue("$last", ReportRange.Key(end));
        using var rows = command.ExecuteReader();
        var notes = new List<DiaryTransferNote>();
        while (rows.Read())
            notes.Add(new(DateOnly.ParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                DiaryNoteTransfer.Normalize(rows.GetString(1))));
        return notes.ToArray();
    }

    internal static void WriteDay(SqliteTransaction transaction, string day, string text)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO diary_notes (day, note) VALUES ($day, $note)
            ON CONFLICT (day) DO UPDATE SET note = excluded.note;
            """;
        command.Parameters.AddWithValue("$day", day);
        command.Parameters.AddWithValue("$note", text);
        command.ExecuteNonQuery();
    }
}
