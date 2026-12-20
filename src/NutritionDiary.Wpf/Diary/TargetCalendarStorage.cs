using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

// Shared with Android. Use the original DayPlan settings layout so existing
// local schedules, backup archives and the Android editor keep working.
internal static class TargetCalendarStorage
{
    private const string Day = "date_targets_";
    private const string Week = "week_targets_";
    private const string Template = "target_template_";
    private static string DateKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Key(ScheduledTarget item) => item.Template is string name ? Template + name :
        (item.Week ? Week : Day) + DateKey(item.Start!.Value);

    internal static ScheduledTarget[] Read(SqliteTransaction tx, DateOnly first, DateOnly last,
        bool dates, bool templates)
    {
        if (!dates && !templates) return [];
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        var clauses = new List<string>();
        if (dates)
        {
            // Include the previous six dates when checking for a week already in progress.
            clauses.Add("key BETWEEN $d1 AND $d2 OR key BETWEEN $w1 AND $w2");
            cmd.Parameters.AddWithValue("$d1", Day + DateKey(first));
            cmd.Parameters.AddWithValue("$d2", Day + DateKey(last));
            cmd.Parameters.AddWithValue("$w1", Week + DateKey(DateOnly.FromDayNumber(Math.Max(0, first.DayNumber - 6))));
            cmd.Parameters.AddWithValue("$w2", Week + DateKey(last));
        }
        if (templates) clauses.Add("key GLOB 'target_template_*'");
        cmd.CommandText = "SELECT key, value FROM settings WHERE " + string.Join(" OR ", clauses) + " ORDER BY key";
        using var rows = cmd.ExecuteReader();
        var result = new List<ScheduledTarget>();
        while (rows.Read())
        {
            var key = rows.GetString(0);
            bool week = key.StartsWith(Week, StringComparison.Ordinal);
            string? name = key.StartsWith(Template, StringComparison.Ordinal) ? key[Template.Length..] : null;
            DateOnly? date = null;
            if (name == null)
            {
                if (!DateOnly.TryParseExact(key[(week ? Week.Length : Day.Length)..], "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    throw new InvalidDataException("Invalid target date.");
                date = parsed;
            }
            if (rows.GetValue(1) is not string { Length: <= 2048 } json)
                throw new InvalidDataException("Invalid saved target.");
            try
            {
                var value = JsonSerializer.Deserialize(json, CalendarJson.Default.ScheduledValues)
                    ?? throw new InvalidDataException("Empty saved target.");
                result.Add(new(date, week, name, value));
            }
            catch (JsonException error) { throw new InvalidDataException("Invalid saved target.", error); }
        }
        ScheduledTarget.Validate(result, DateOnly.MinValue, DateOnly.MaxValue);
        return result.ToArray();
    }

    // Review a fixed snapshot so the encrypted file contains exactly the items shown.
    // Extending a boundary to include the rest of a week can also include more day overrides.
    internal static CalendarExportPreview Preview(SqliteConnection db, DateOnly first, DateOnly last, DiaryExportContent mode)
    {
        if (first > last || !(mode.IncludeCalendar || mode.IncludeTemplates) || mode.IncludeDiary ||
            mode.IncludeTargets || mode.IncludeCustomFoods || mode.IncludeSavedMeals || mode.IncludeMealDrafts)
            throw new ArgumentException("Choose a target export and a valid date range.");
        using var tx = db.BeginTransaction(deferred: true);
        var items = Read(tx, first, last, mode.IncludeCalendar, mode.IncludeTemplates);
        DateOnly start = first, end = last;
        foreach (var week in items.Where(t => t.Week))
        {
            if (week.Start < start) start = week.Start.Value;
            if (week.End > end) end = week.End.Value;
        }
        bool expanded = start != first || end != last;
        if (expanded) items = Export(tx, start, end, true, mode.IncludeTemplates);
        ScheduledTarget.Validate(items, start, end);
        if (items.Length == 0) throw new InvalidDataException(mode.IncludeTemplates && mode.IncludeCalendar
            ? "No custom dates in this range or saved templates. Try another range."
            : mode.IncludeCalendar ? "No custom targets in this range." : "Save a target template first.");
        return new(new AndroidDiaryFile(start, end, []) { Calendar = items }, expanded, mode);
    }

    internal static ScheduledTarget[] Export(SqliteTransaction tx, DateOnly first, DateOnly last, bool dates, bool templates)
    {
        var result = Read(tx, first, last, dates, templates);
        var partial = result.FirstOrDefault(t => t.Week && (t.Start < first || t.End > last));
        if (partial != null)
            throw new InvalidDataException($"Include the full week of {partial.Start:MMM d} – {partial.End:MMM d, yyyy} or leave it out of the range.");
        ScheduledTarget.Validate(result, first, last);
        return result;
    }

    internal static CalendarDifference[] Compare(SqliteTransaction tx, IReadOnlyList<ScheduledTarget> incoming)
    {
        if (incoming.Count == 0) return [];
        ScheduledTarget.Validate(incoming, DateOnly.MinValue, DateOnly.MaxValue);
        var dated = incoming.Where(t => t.Start != null).ToArray();
        var existing = Read(tx, dated.Min(t => t.Start) ?? DateOnly.MinValue,
            dated.Max(t => t.End) ?? DateOnly.MinValue, dated.Length > 0, dated.Length != incoming.Count);
        var local = existing.ToDictionary(Key, StringComparer.OrdinalIgnoreCase);
        var occupied = new Dictionary<DateOnly, DateOnly>();
        foreach (var week in existing.Where(t => t.Week))
            for (int i = 0; i < 7; i++) occupied.Add(week.Start!.Value.AddDays(i), week.Start.Value);
        var changes = new List<CalendarDifference>();
        foreach (var item in incoming)
        {
            local.TryGetValue(Key(item), out var previous);
            if (previous?.Values == item.Values) continue;
            DateOnly? overlap = null;
            if (item.Week && previous == null)
                for (int i = 0; i < 7; i++)
                    if (occupied.TryGetValue(item.Start!.Value.AddDays(i), out var other)) { overlap = other; break; }
            changes.Add(new(item, previous, overlap));
        }
        return changes.OrderBy(c => c.Incoming.Start).ThenByDescending(c => c.Incoming.Week)
            .ThenBy(c => c.Incoming.Template, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static bool Matches(CalendarDifference[] changes, IReadOnlyList<CalendarChoice>? choices) =>
        (choices?.Count ?? 0) == changes.Length && (choices == null ||
            choices.Select((c, i) => c.Difference == changes[i] && (!c.UseIncoming || changes[i].Allowed)).All(v => v));

    internal static CalendarResult Apply(SqliteTransaction tx, IReadOnlyList<CalendarChoice> choices)
    {
        int applied = 0;
        foreach (var choice in choices.Where(c => c.UseIncoming))
        {
            var change = choice.Difference;
            if (!change.Allowed) throw new InvalidOperationException("Adjust overlapping weeks before importing.");
            // Preserve the spelling of existing case-insensitive template keys.
            Write(tx, change.Local ?? change.Incoming, change.Incoming.Values);
            applied++;
        }
        if (choices.Any(c => c.UseIncoming && c.Difference.Incoming.Start != null))
        {
            using var clear = tx.Connection!.CreateCommand();
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM settings WHERE key='last_target_revision'";
            clear.ExecuteNonQuery();
        }
        return new(applied, choices.Count - applied);
    }

    internal static void Write(SqliteTransaction tx, ScheduledTarget key, ScheduledValues? values)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = values == null ? "DELETE FROM settings WHERE key=$key" :
            "INSERT INTO settings(key,value) VALUES($key,$value) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        cmd.Parameters.AddWithValue("$key", Key(key));
        if (values != null)
        {
            ScheduledTarget.Validate([key with { Values = values }], DateOnly.MinValue, DateOnly.MaxValue);
            cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(values, CalendarJson.Default.ScheduledValues));
        }
        cmd.ExecuteNonQuery();
    }
}

internal sealed record CalendarExportPreview(AndroidDiaryFile File, bool Expanded, DiaryExportContent Mode)
{
    internal string Summary
    {
        get
        {
            var lines = new List<string>();
            if (Expanded) lines.Add("To include complete weeks, use this wider range and all its custom days.");
            if (Mode.IncludeCalendar)
            {
                lines.Add($"{File.Start:MMM d, yyyy} – {File.End:MMM d, yyyy}");
                lines.Add($"Custom weeks   {File.Calendar.Count(t => t.Week)}");
                lines.Add($"Custom days   {File.Calendar.Count(t => t.Start != null && !t.Week)}");
            }
            if (Mode.IncludeTemplates) lines.Add($"Saved templates   {File.Calendar.Count(t => t.Template != null)}");
            lines.Add("The receiving device can review each change. Profile defaults stay on this device.");
            return string.Join("\n\n", lines);
        }
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(ScheduledValues))]
internal sealed partial class CalendarJson : JsonSerializerContext;
