using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// A slot represents a stored override, never a copy of the effective profile.
// This distinction preserves inheritance (including blank macros) across copies and undo.
internal sealed record TargetSlot(DateOnly Date, bool Week, DayPlan? Before, DayPlan? After)
{
    internal DateOnly Last => Week ? Date.AddDays(6) : Date;
    internal bool Valid => (!Week || Date.DayNumber <= DateOnly.MaxValue.DayNumber - 6)
        && Before != After && (Before == null || TargetDate.Valid(Before.Value))
        && (After == null || TargetDate.Valid(After.Value));
}

internal sealed record TargetRevision(Guid Id, TargetSlot[] Edits)
{
    // A move can change both ends of twelve weeks and all of their individual dates.
    internal bool Valid
    {
        get
        {
            if (Id == Guid.Empty || Edits is not { Length: > 0 and <= 192 }
                || Edits.Any(e => e is not { Valid: true })
                || Edits.DistinctBy(e => (e.Week, e.Date)).Count() != Edits.Length) return false;
            var weeks = Edits.Where(e => e.Week).OrderBy(e => e.Date).ToArray();
            return weeks.Length <= 24 && !weeks.Zip(weeks.Skip(1)).Any(p => p.First.Last >= p.Second.Date);
        }
    }

    internal bool Editable(DateOnly today) => Edits.All(e => e.Week ? e.Date > today : e.Date >= today);
}

internal sealed record TargetDifference(TargetDate Before, TargetDate After);
internal sealed record TargetReview(string Action, TargetRevision Revision, WaterUnit Unit,
    ReviewPeriod[] Ranges, TargetDate[] Snapshot, TargetDifference[] Differences, Guid? UndoId, string? Description)
{
    internal int WeekCount => Revision.Edits.Count(e => e.Week);
    internal int DayCount => Revision.Edits.Length - WeekCount;
}

internal sealed partial class DiaryStore
{
    private const string TargetUndoKey = "last_target_revision";

    private static TargetRevision? ReadTargetUndo(SqliteConnection db, SqliteTransaction? tx)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM settings WHERE key = $key";
        cmd.Parameters.AddWithValue("$key", TargetUndoKey);
        var raw = cmd.ExecuteScalar();
        if (raw == null) return null;
        try
        {
            if (raw is string { Length: < 262144 } json &&
                JsonSerializer.Deserialize(json, DiaryJsonContext.Default.TargetRevision) is { Valid: true } result)
                return result;
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid saved target undo.", ex); }
        throw new InvalidDataException("Invalid saved target undo.");
    }

    private static TargetDate[] TargetSnapshot(SqliteConnection db, SqliteTransaction tx, ReviewPeriod[] ranges)
    {
        var snapshot = new List<TargetDate>();
        foreach (var period in ranges)
        {
            var schedule = ScheduleFor(db, tx, period.First, period.Last);
            for (int i = 0; i < period.Count; i++) snapshot.Add(schedule(period.First.AddDays(i)));
        }
        return snapshot.ToArray();
    }

    private static TargetReview BuildTargetReview(SqliteConnection db, SqliteTransaction tx, string action,
        IEnumerable<TargetSlot> edits, ReviewPeriod[] ranges, Guid? undo = null, string? description = null)
    {
        var revision = new TargetRevision(Guid.NewGuid(), edits.Where(e => e.Before != e.After).ToArray());
        if (revision.Edits.Length == 0) throw new InvalidOperationException("These targets are already in place.");
        if (!revision.Valid) throw new InvalidOperationException("Check the target dates and amounts.");
        var snapshot = TargetSnapshot(db, tx, ranges);
        var dates = snapshot.ToDictionary(d => d.Date);
        var weeks = new Dictionary<DateOnly, TargetSlot>();
        var days = new Dictionary<DateOnly, TargetSlot>();
        foreach (var slot in revision.Edits)
        {
            for (int i = 0; i < (slot.Week ? 7 : 1); i++)
            {
                var day = dates[slot.Date.AddDays(i)];
                var previous = slot.Week ? day.Week?.Values : day.Override;
                if (previous != slot.Before || slot.Week && day.Week is { } week && week.Period.First != slot.Date)
                    throw new InvalidOperationException("The schedule has changed. Review the calendar again.");
                (slot.Week ? weeks : days).Add(day.Date, slot);
            }
        }
        var differences = new List<TargetDifference>();
        foreach (var before in snapshot)
        {
            var after = before;
            if (weeks.TryGetValue(before.Date, out var w))
                after = after with { Week = w.After is { } value ? new(new(w.Date, w.Last), value) : null };
            if (days.TryGetValue(before.Date, out var d))
                after = after with { Override = d.After };
            if (before != after) differences.Add(new(before, after));
        }
        return new(action, revision, ReadWaterUnit(db, tx), ranges, snapshot, differences.ToArray(), undo, description);
    }

    internal TargetReview PreviewTargetTransfer(DateOnly from, DateOnly to, int weeks, bool move)
    {
        if (weeks is < 1 or > WeekPlanning.MaxWeeks)
            throw new ArgumentException("Choose 1 to 12 weeks.");
        int length = 7 * weeks;
        var source = new ReviewPeriod(from, from.AddDays(length - 1));
        var destination = new ReviewPeriod(to, to.AddDays(length - 1));
        var today = PlanDay();
        if (to <= today || move && from <= today)
            throw new InvalidOperationException("Move only future schedules. Choose a future destination.");
        if (source.First <= destination.Last && source.Last >= destination.First)
            throw new InvalidOperationException("Choose dates outside the original schedule.");
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var saved = ReadWeekTargets(db, tx, from, source.Last);
        if (saved.Any(w => w.Period.First < from || w.Period.Last > source.Last))
            throw new InvalidOperationException("Include each full custom week. Adjust the start date or duration.");
        var daily = ReadDateTargets(db, tx, from, source.Last);
        if (saved.Length + daily.Count == 0)
            throw new InvalidOperationException("There are no custom targets in those dates.");
        if (ReadWeekTargets(db, tx, to, destination.Last).Length != 0 ||
            ReadDateTargets(db, tx, to, destination.Last).Count != 0)
            throw new InvalidOperationException("The destination already has custom targets. Choose an empty range.");
        var edits = new List<TargetSlot>();
        foreach (var week in saved) Transfer(week.Period.First, true, week.Values);
        foreach (var day in daily) Transfer(day.Key, false, day.Value);
        string description = $"From {source.Label}\nTo {destination.Label}";
        return BuildTargetReview(db, tx, move ? "Move schedule" : "Copy schedule", edits,
            [source, destination], description: description);

        void Transfer(DateOnly date, bool week, DayPlan values)
        {
            if (move) edits.Add(new(date, week, values, null));
            edits.Add(new(to.AddDays(date.DayNumber - from.DayNumber), week, null, values));
        }
    }

    internal TargetReview PreviewTargetUndo()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var last = ReadTargetUndo(db, tx);
        if (last == null || !last.Editable(PlanDay()))
            throw new InvalidOperationException("The last schedule change can no longer be undone.");
        // Split distant dates so a move across several years never reads the gap.
        var ranges = new List<ReviewPeriod>();
        foreach (var edit in last.Edits.OrderBy(e => e.Date))
        {
            if (ranges.Count == 0 || edit.Date.DayNumber - ranges[^1].Last.DayNumber > 7)
                ranges.Add(new(edit.Date, edit.Last));
            else if (edit.Last > ranges[^1].Last)
                ranges[^1] = new(ranges[^1].First, edit.Last);
        }
        return BuildTargetReview(db, tx, "Undo change",
            last.Edits.Select(e => e with { Before = e.After, After = e.Before }), ranges.ToArray(), last.Id);
    }

    internal void CommitTargetReview(TargetReview review)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (!review.Revision.Valid || !review.Revision.Editable(PlanDay()))
            throw new InvalidOperationException("These dates can no longer be changed. Reopen the planner.");
        if (review.UndoId is { } undoId && ReadTargetUndo(db, tx)?.Id != undoId ||
            ReadWaterUnit(db, tx) != review.Unit || !TargetSnapshot(db, tx, review.Ranges).SequenceEqual(review.Snapshot))
            throw new InvalidOperationException("The schedule changed after preview. Go back and review the dates again.");
        foreach (var slot in review.Revision.Edits)
            WriteTemporaryTargets(db, tx, (slot.Week ? WeekTargetsPrefix : DateTargetsPrefix) + DayKey(slot.Date), slot.After);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM settings WHERE key = $key";
        cmd.Parameters.AddWithValue("$key", TargetUndoKey);
        if (review.UndoId == null)
        {
            cmd.CommandText = "INSERT OR REPLACE INTO settings (key,value) VALUES ($key,$json)";
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(review.Revision, DiaryJsonContext.Default.TargetRevision));
        }
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
}
