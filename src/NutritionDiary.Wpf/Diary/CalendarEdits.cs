using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed record CalendarEdit(DateOnly Date, bool Week, ScheduledValues? Before, ScheduledValues? After)
{
    internal DateOnly End => Week ? Date.AddDays(6) : Date;
    public string Previous => Before?.Summary ?? "No override";
    public string Next => After?.Summary ?? "Use underlying targets";
    public string Label => Week ? $"Week · {Date:MMM d} – {End:MMM d, yyyy}" : $"Day · {Date:ddd, MMM d, yyyy}";
}

// Matches the existing Android undo record, including the stored overrides rather than resolved profile values.
internal sealed record CalendarRevision(Guid Id, CalendarEdit[] Edits)
{
    internal bool Editable(DateOnly today) => Edits.All(e => e.Week ? e.Date > today : e.Date >= today);

    internal void Validate()
    {
        if (Id == Guid.Empty || Edits is not { Length: > 0 and <= 192 } ||
            Edits.Any(e => e == null || e.Before == e.After || e.Before is { Valid: false } ||
                e.After is { Valid: false } || e.Week && e.Date.DayNumber > DateOnly.MaxValue.DayNumber - 6) ||
            Edits.DistinctBy(e => (e.Date, e.Week)).Count() != Edits.Length)
            throw new InvalidDataException("Invalid saved target change.");
        var weeks = Edits.Where(e => e.Week).OrderBy(e => e.Date).ToArray();
        if (weeks.Length > 24 || weeks.Zip(weeks.Skip(1)).Any(pair => pair.First.End >= pair.Second.Date))
            throw new InvalidDataException("Invalid saved target weeks.");
    }
}

internal sealed record CalendarSpan(DateOnly First, DateOnly Last, ScheduledTarget[] Items)
{
    internal static CalendarSpan Read(SqliteTransaction tx, DateOnly first, DateOnly last) =>
        new(first, last, TargetCalendarStorage.Read(tx, first, last, true, false));
    internal bool Matches(SqliteTransaction tx) =>
        Items.SequenceEqual(TargetCalendarStorage.Read(tx, First, Last, true, false));
    internal ScheduledValues? Existing(DateOnly date, bool week) =>
        Items.SingleOrDefault(t => t.Week == week && t.Start == date)?.Values;
}

internal sealed record CalendarEdits(string Title, string Detail, CalendarRevision Revision, CalendarSpan[] Ranges,
    Guid? UndoId = null)
{
    private const string UndoKey = "last_target_revision";
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, IgnoreReadOnlyProperties = true
    };

    internal static CalendarRevision? ReadUndo(SqliteTransaction tx)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM settings WHERE key=$key";
        cmd.Parameters.AddWithValue("$key", UndoKey);
        var json = cmd.ExecuteScalar();
        if (json == null) return null;
        try
        {
            if (json is string { Length: < 262144 } text &&
                JsonSerializer.Deserialize<CalendarRevision>(text, Json) is { } revision)
            {
                revision.Validate();
                return revision;
            }
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid saved calendar undo.", ex); }
        throw new InvalidDataException("Invalid saved calendar undo.");
    }

    internal static CalendarEdits Plan(SqliteConnection db, DateOnly first, bool weekly, ScheduledValues? values,
        int duration, int mask, DateOnly today)
    {
        var dates = TargetRecurrence.Dates(first, duration, mask, weekly);
        var end = weekly ? dates[^1].AddDays(6) : dates[^1];
        using var tx = db.BeginTransaction(deferred: true);
        var range = CalendarSpan.Read(tx, dates[0], end);
        if (weekly && range.Items.Any(t => t.Week && !dates.Contains(t.Start!.Value)))
            throw new InvalidOperationException("A different week overlaps these dates. Choose its start or an empty week.");
        var edits = dates.Select(d => new CalendarEdit(d, weekly, range.Existing(d, weekly), values))
            .Where(e => e.Before != e.After).ToArray();
        if (edits.Length == 0) throw new InvalidOperationException("These dates already have the requested settings.");
        var detail = $"{dates[0]:MMM d, yyyy} – {end:MMM d, yyyy} · {edits.Length} changes";
        if (weekly) detail += $" · {range.Items.Count(t => !t.Week)} individual day overrides kept";
        return Create(values == null ? "Remove targets" : "Save targets", detail, edits, [range], today);
    }

    internal static CalendarEdits Transfer(SqliteConnection db, DateOnly from, DateOnly to, int weeks,
        bool move, DateOnly today)
    {
        if (weeks is < 1 or > TargetRecurrence.MaxWeeks) throw new ArgumentException("Choose 1 to 12 weeks.");
        if (to <= today || move && from <= today)
            throw new InvalidOperationException("Choose a future destination. Only future schedules can be moved.");
        int length = weeks * 7;
        var sourceEnd = from.AddDays(length - 1);
        var targetEnd = to.AddDays(length - 1);
        if (from <= targetEnd && to <= sourceEnd)
            throw new InvalidOperationException("The new dates must be outside the original schedule.");
        using var tx = db.BeginTransaction(deferred: true);
        var source = CalendarSpan.Read(tx, from, sourceEnd);
        var destination = CalendarSpan.Read(tx, to, targetEnd);
        if (source.Items.Length == 0) throw new InvalidOperationException("There are no custom targets in the original dates.");
        if (source.Items.Any(t => t.Start < from || t.End > sourceEnd))
            throw new InvalidOperationException("Include each full custom week. Adjust the start or duration.");
        if (destination.Items.Length != 0)
            throw new InvalidOperationException("Those dates already have custom targets. Choose an empty range.");
        var edits = new List<CalendarEdit>();
        foreach (var target in source.Items)
        {
            var date = target.Start!.Value;
            if (move) edits.Add(new(date, target.Week, target.Values, null));
            edits.Add(new(to.AddDays(date.DayNumber - from.DayNumber), target.Week, null, target.Values));
        }
        string detail = $"From {from:MMM d, yyyy} – {sourceEnd:MMM d, yyyy}\nTo {to:MMM d, yyyy} – {targetEnd:MMM d, yyyy}";
        return Create(move ? "Move schedule" : "Copy schedule", detail, edits.ToArray(), [source, destination], today);
    }

    private static CalendarEdits Create(string title, string detail, CalendarEdit[] edits, CalendarSpan[] ranges, DateOnly today)
    {
        var revision = new CalendarRevision(Guid.NewGuid(), edits);
        revision.Validate();
        if (!revision.Editable(today)) throw new InvalidOperationException("Choose days from today or weeks starting in the future.");
        return new(title, detail, revision, ranges);
    }

    internal static CalendarEdits Undo(SqliteConnection db, DateOnly today)
    {
        using var tx = db.BeginTransaction(deferred: true);
        var saved = ReadUndo(tx);
        if (saved == null || !saved.Editable(today))
            throw new InvalidOperationException("The last change can no longer be undone.");
        var reverse = saved.Edits.OrderBy(e => e.Date).Select(e => e with { Before = e.After, After = e.Before }).ToArray();
        // A move can span years. Only re-read the short intervals touched by the original edit.
        var spans = new List<(DateOnly Start, DateOnly End)>();
        foreach (var edit in reverse)
        {
            if (spans.Count == 0 || edit.Date.DayNumber - spans[^1].End.DayNumber > 7)
                spans.Add((edit.Date, edit.End));
            else if (edit.End > spans[^1].End) spans[^1] = (spans[^1].Start, edit.End);
        }
        var ranges = spans.Select(s => CalendarSpan.Read(tx, s.Start, s.End)).ToArray();
        return new("Undo last change", "Restore the previous settings on these dates.",
            new(Guid.NewGuid(), reverse), ranges, saved.Id);
    }

    internal void Commit(SqliteConnection db, DateOnly today)
    {
        Revision.Validate();
        using var tx = db.BeginTransaction();
        if (!Revision.Editable(today) || UndoId != null && ReadUndo(tx)?.Id != UndoId || Ranges.Any(r => !r.Matches(tx)))
            throw new InvalidOperationException("The schedule changed after review. Reopen the calendar and check the dates.");
        foreach (var edit in Revision.Edits)
        {
            var span = Ranges.Single(r => r.First <= edit.Date && r.Last >= edit.End);
            if (span.Existing(edit.Date, edit.Week) != edit.Before || edit.Week &&
                span.Items.Any(t => t.Week && t.Start != edit.Date && t.Start <= edit.End && t.End >= edit.Date))
                throw new InvalidOperationException("An affected target has changed. Check the dates again.");
            TargetCalendarStorage.Write(tx, new(edit.Date, edit.Week, null, (edit.After ?? edit.Before)!), edit.After);
        }
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "DELETE FROM settings WHERE key=$key";
        command.Parameters.AddWithValue("$key", UndoKey);
        if (UndoId == null)
        {
            command.CommandText = "INSERT OR REPLACE INTO settings(key,value) VALUES($key,$json)";
            command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(Revision, Json));
        }
        command.ExecuteNonQuery();
        tx.Commit();
    }
}
