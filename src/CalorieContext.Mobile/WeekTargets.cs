using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// A temporary plan never changes Profile, the dated baseline or a linked estimate.
// A group with no values inherits the profile for each date in the week.
internal sealed record WeekTargets(ReviewPeriod Period, DayPlan Values)
{
    internal bool Valid => Period.Count == 7 && Values.IsValid && (Values.Targets.HasValues || Values.Water != null)
        && Values is { WeightKg: null, Goal: null, Reason: TargetChange.Earlier };

    internal DayPlan Apply(DayPlan baseline) => baseline with
    {
        Targets = Values.Targets.HasValues ? Values.Targets : baseline.Targets,
        Split = Values.Targets.HasValues ? Values.Split : baseline.Split,
        Water = Values.Water ?? baseline.Water
    };
}

internal sealed record WeekPlanning(ReviewPeriod Period, DayPlan Profile, WaterUnit Unit, WeekTargets? Saved,
    WeekTargets? Active);

internal sealed partial class DiaryStore
{
    private const string WeekTargetsPrefix = "week_targets_";

    private static WeekTargets[] ReadWeekTargets(SqliteConnection db, SqliteTransaction? tx, DateOnly first,
        DateOnly last, bool validate = false)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = validate
            ? "SELECT key,value FROM settings WHERE key GLOB 'week_targets_*' ORDER BY key;"
            : "SELECT key,value FROM settings WHERE key BETWEEN $start AND $last ORDER BY key;";
        if (!validate)
        {
            cmd.Parameters.AddWithValue("$start", WeekTargetsPrefix + DayKey(DateOnly.FromDayNumber(Math.Max(0, first.DayNumber - 6))));
            cmd.Parameters.AddWithValue("$last", WeekTargetsPrefix + DayKey(last));
        }

        var weeks = new List<WeekTargets>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string key = reader.GetString(0);
            var date = ReadDayKey(key[WeekTargetsPrefix.Length..]);
            if (date.DayNumber > DateOnly.MaxValue.DayNumber - 6 || key != WeekTargetsPrefix + DayKey(date)
                || weeks.Count > 0 && weeks[^1].Period.Last >= date)
                throw new InvalidDataException("Invalid or overlapping weekly targets.");
            var week = new WeekTargets(new(date, date.AddDays(6)), DecodePlanValue(reader.GetValue(1)));
            if (!week.Valid) throw new InvalidDataException("Invalid weekly targets.");
            weeks.Add(week);
        }
        return weeks.ToArray();
    }

    internal WeekPlanning ReadWeekPlanning()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var mode = ReadOverviewSettings(cmd).Week;
        var today = PlanDay();
        var upcoming = ReviewPeriod.Upcoming(today, mode);
        // A new week boundary can fall inside the active plan. Its replacement
        // then starts beyond the next calendar week, so look for any pending plan.
        var weeks = ReadWeekTargets(db, tx, today, DateOnly.MaxValue);
        var active = weeks.FirstOrDefault(w => w.Period.First <= today);
        var pending = weeks.FirstOrDefault(w => w.Period.First > today);
        // Changing the week start can't move a saved plan or overlap a week underway.
        if (active is not null && active.Period.Last >= upcoming.First)
            upcoming = ReviewPeriod.Upcoming(active.Period.Last, mode);
        return new(pending?.Period ?? upcoming, CurrentPlan(db, tx), ReadWaterUnit(db, tx), pending, active);
    }

    internal void SaveWeekTargets(WeekPlanning expected, DayPlan? values)
    {
        var period = expected.Period;
        var updated = values.HasValue ? new WeekTargets(period, values.Value) : null;
        if (period.Count != 7 || updated is { Valid: false } || updated == null && expected.Saved == null)
            throw new ArgumentException("Choose at least one target.");
        using var db = Open();
        using var tx = db.BeginTransaction();
        var saved = ReadWeekTargets(db, tx, period.First, period.Last);
        if (period.First <= PlanDay() || saved.Length > 1 || saved.FirstOrDefault() != expected.Saved ||
            expected.Saved != null && expected.Saved.Period != period || CurrentPlan(db, tx) != expected.Profile ||
            ReadWaterUnit(db, tx) != expected.Unit)
            throw new InvalidOperationException("The week or your goals changed. Reopen the planner.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = updated == null ? "DELETE FROM settings WHERE key = $key;" : """
            INSERT INTO settings(key,value) VALUES($key,$value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$key", WeekTargetsPrefix + DayKey(period.First));
        if (updated != null)
            cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(updated.Values, DiaryJsonContext.Default.DayPlan));
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
}
