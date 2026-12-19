using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// Inherit nutrition as one group so that a percentage split can never be paired with
// calories from a different plan. Water is independent at every level.
internal sealed record TargetDate(DateOnly Date, DayPlan Profile, WeekTargets? Week, DayPlan? Override)
{
    internal DayPlan Base => Week?.Apply(Profile) ?? Profile;
    internal DayPlan Effective => Override is { } day ? Apply(Base, day) : Base;
    internal string NutritionSource => Override?.Targets.HasValues == true ? "Day" :
        Week?.Values.Targets.HasValues == true ? "Week" : "Profile";
    internal string WaterSource => Override?.Water != null ? "Day" : Week?.Values.Water != null ? "Week" : "Profile";

    internal static bool Valid(DayPlan plan) => plan.IsValid && (plan.Targets.HasValues || plan.Water != null)
        && plan is { WeightKg: null, Goal: null, Reason: TargetChange.Earlier };

    internal static DayPlan Apply(DayPlan baseline, DayPlan change) => baseline with
    {
        Targets = change.Targets.HasValues ? change.Targets : baseline.Targets,
        Split = change.Targets.HasValues ? change.Split : baseline.Split,
        Water = change.Water ?? baseline.Water
    };
}

internal sealed record TargetMonth(ReviewWeek Mode, WaterUnit Unit, TargetDate[] Dates, bool CanUndo);
internal sealed record TargetTemplate(string Name, DayPlan Values)
{
    internal const int MaxLength = 40;
    internal bool Valid => Name.Length is > 0 and <= MaxLength && Name.Trim() == Name &&
        !Name.Any(char.IsControl) && !Name.Contains('\u2028') && !Name.Contains('\u2029') && TargetDate.Valid(Values);
}

internal sealed record WeekPlanning(ReviewPeriod Period, DayPlan Profile, WaterUnit Unit, WeekTargets? Active,
    WeekTargets[] Weeks, Dictionary<DateOnly, DayPlan> Days, TargetTemplate[] Templates)
{
    internal const int MaxWeeks = 12;
    internal bool IsDay => Period.Count == 1;
    internal WeekTargets? Saved => Weeks.FirstOrDefault(w => w.Period == Period);
    internal DayPlan? Existing => IsDay ? Days.TryGetValue(Period.First, out var value) ? value : null : Saved?.Values;
    internal DayPlan Fallback => IsDay && Weeks.FirstOrDefault() is { } w && w.Period.First <= Period.First
        ? w.Apply(Profile) : Profile;

    // Bits correspond to the seven consecutive dates starting with the selected day.
    internal DateOnly[] Selection(int repeat, int mask)
    {
        if (repeat is < 1 or > MaxWeeks || mask is < 1 or > 127 || !IsDay && (mask != 1 || Period.Count != 7))
            throw new ArgumentException("Choose a duration and at least one weekday.");
        var dates = Enumerable.Range(0, 7 * repeat).Where(i => (mask & (1 << (i % 7))) != 0)
            .Select(Period.First.AddDays).ToArray();
        if (!IsDay && dates[^1].DayNumber > DateOnly.MaxValue.DayNumber - 6)
            throw new ArgumentException("Choose an earlier week.");
        return dates;
    }

    internal int ExistingCount(DateOnly[] dates) => dates.Count(day => IsDay ? Days.ContainsKey(day) :
        Weeks.Any(w => w.Period.First == day));

    internal int PreservedDays(DateOnly[] dates) => IsDay ? 0 :
        Days.Keys.Count(day => day >= dates[0] && day <= dates[^1].AddDays(6));
}

internal sealed partial class DiaryStore
{
    private const string DateTargetsPrefix = "date_targets_";
    private const string TargetTemplatePrefix = "target_template_";

    internal TargetMonth ReadTargetMonth(DateOnly date)
    {
        var start = new DateOnly(date.Year, date.Month, 1);
        int count = DateTime.DaysInMonth(date.Year, date.Month);
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var schedule = ScheduleFor(db, tx, start, start.AddDays(count - 1));
        return new(ReadOverviewSettings(cmd).Week, ReadWaterUnit(db, tx),
            Enumerable.Range(0, count).Select(i => schedule(start.AddDays(i))).ToArray(),
            ReadTargetUndo(db, tx)?.Editable(PlanDay()) == true);
    }

    private static Dictionary<DateOnly, DayPlan> ReadDateTargets(SqliteConnection db, SqliteTransaction? tx,
        DateOnly first, DateOnly last, bool validate = false)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = validate
            ? "SELECT key,value FROM settings WHERE key GLOB 'date_targets_*';"
            : "SELECT key,value FROM settings WHERE key BETWEEN $first AND $last;";
        if (!validate)
        {
            cmd.Parameters.AddWithValue("$first", DateTargetsPrefix + DayKey(first));
            cmd.Parameters.AddWithValue("$last", DateTargetsPrefix + DayKey(last));
        }
        using var rows = cmd.ExecuteReader();
        var days = new Dictionary<DateOnly, DayPlan>();
        while (rows.Read())
        {
            var key = rows.GetString(0);
            var date = ReadDayKey(key[DateTargetsPrefix.Length..]);
            var plan = DecodePlanValue(rows.GetValue(1));
            if (key != DateTargetsPrefix + DayKey(date) || !TargetDate.Valid(plan) || !days.TryAdd(date, plan))
                throw new InvalidDataException("Invalid date target.");
        }
        return days;
    }

    private static TargetTemplate[] ReadTargetTemplates(SqliteConnection db, SqliteTransaction? tx)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT key,value FROM settings WHERE key GLOB 'target_template_*' ORDER BY key COLLATE NOCASE;";
        using var rows = cmd.ExecuteReader();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var templates = new List<TargetTemplate>();
        while (rows.Read())
        {
            var item = new TargetTemplate(rows.GetString(0)[TargetTemplatePrefix.Length..], DecodePlanValue(rows.GetValue(1)));
            if (!item.Valid || !names.Add(item.Name)) throw new InvalidDataException("Invalid or duplicate target template.");
            templates.Add(item);
        }
        return templates.ToArray();
    }

    internal TargetTemplate[] ChangeTargetTemplate(string name, TargetTemplate? expected, DayPlan? change)
    {
        if (change.HasValue && !new TargetTemplate(name, change.Value).Valid || change == null && expected == null)
            throw new ArgumentException("Enter a name and at least one valid target.");
        using var db = Open();
        using var tx = db.BeginTransaction();
        var found = ReadTargetTemplates(db, tx).FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (expected != found) throw new InvalidOperationException("Templates changed. Reopen the planner.");
        // Plans are independent snapshots. Deleting or changing a template never rewrites the calendar.
        WriteTemporaryTargets(db, tx, TargetTemplatePrefix + (found?.Name ?? name), change);
        var result = ReadTargetTemplates(db, tx);
        tx.Commit();
        return result;
    }

    internal WeekPlanning ReadTargetEdit(DateOnly start, bool day)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadTargetEdit(db, tx, start, day, null);
    }

    private static WeekPlanning ReadTargetEdit(SqliteConnection db, SqliteTransaction tx, DateOnly start, bool day, WeekTargets? active)
    {
        var last = DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, start.DayNumber + WeekPlanning.MaxWeeks * 7 - 1));
        if (!day && last.DayNumber - start.DayNumber < 6) throw new ArgumentException("Choose an earlier week.");
        return new(new(start, day ? start : start.AddDays(6)), CurrentPlan(db, tx), ReadWaterUnit(db, tx), active,
            ReadWeekTargets(db, tx, start, last), ReadDateTargets(db, tx, start, last), ReadTargetTemplates(db, tx));
    }

    internal void SaveTargetSchedule(WeekPlanning expected, DayPlan? change, int repeat, int mask) =>
        CommitTargetReview(PreviewTargetSchedule(expected, change, repeat, mask));

    internal TargetReview PreviewTargetSchedule(WeekPlanning expected, DayPlan? change, int repeat, int mask)
    {
        var dates = expected.Selection(repeat, mask);
        if (change is { } plan && !TargetDate.Valid(plan) || change == null && expected.ExistingCount(dates) == 0)
            throw new ArgumentException("Choose at least one target.");
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var today = PlanDay();
        if (dates[0] < today || !expected.IsDay && dates[0] == today)
            throw new InvalidOperationException("Choose today or later for days, or a future start for a week.");

        // Check the editor's original snapshot. Commit also verifies every date shown in the preview.
        var last = expected.IsDay ? dates[^1] : dates[^1].AddDays(6);
        var weeks = ReadWeekTargets(db, tx, dates[0], last);
        var days = ReadDateTargets(db, tx, dates[0], last);
        if (CurrentPlan(db, tx) != expected.Profile || ReadWaterUnit(db, tx) != expected.Unit ||
            !weeks.SequenceEqual(expected.Weeks.Where(w => w.Period.First <= last && w.Period.Last >= dates[0])) ||
            !days.OrderBy(p => p.Key).SequenceEqual(expected.Days.Where(p => p.Key >= dates[0] && p.Key <= last).OrderBy(p => p.Key)))
            throw new InvalidOperationException("Targets changed. Reopen the planner before saving.");
        if (!expected.IsDay && weeks.FirstOrDefault(w => !dates.Contains(w.Period.First)) is { } conflict)
            throw new InvalidOperationException($"Overlaps {conflict.Period.Label}. Select that week or choose a different start.");

        var edits = dates.Select(date => new TargetSlot(date, !expected.IsDay,
            expected.IsDay ? days.TryGetValue(date, out var old) ? old : null :
                weeks.FirstOrDefault(w => w.Period.First == date)?.Values, change));
        var action = change == null ? "Remove targets" : "Save targets";
        return BuildTargetReview(db, tx, action, edits, [new(dates[0], last)]);
    }

    private static void WriteTemporaryTargets(SqliteConnection db, SqliteTransaction tx, string key, DayPlan? values)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = values == null ? "DELETE FROM settings WHERE key = $key;" : """
            INSERT INTO settings(key,value) VALUES($key,$value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        if (values.HasValue)
            cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(values.Value, DiaryJsonContext.Default.DayPlan));
        cmd.ExecuteNonQuery();
    }
}
