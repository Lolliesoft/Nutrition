using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal readonly record struct DayPlan([property: System.Text.Json.Serialization.JsonRequired] DiaryTargets Targets, int? Water, MacroSplit? Split = null,
    double? WeightKg = null, WeightGoal? Goal = null, TargetChange Reason = TargetChange.Earlier)
{
    // Only a weight change explicitly scheduled by this version can be replaced
    // before its start date. Older same-day weight changes remain clock-protected.
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    internal bool Scheduled { get; init; }

    internal bool IsValid => new[] { Targets.Calories, Targets.Protein, Targets.Carbs, Targets.Fat }
        .All(n => n is null || DiaryTargetTransfer.IsValidAmount(n.Value))
        && (Split is null || Split.Value.Calculate(Targets.Calories) == Targets)
        && (Water is null || WaterEntry.IsValidAmount(Water.Value))
        && (WeightKg is null || WeightCheckIn.IsValidAmount(WeightKg.Value, WeightUnit.Kilograms))
        && (Goal is null || Enum.IsDefined(Goal.Value)) && Enum.IsDefined(Reason)
        && (!Scheduled || Reason is TargetChange.ReviewedWeight or TargetChange.AutomaticWeight);
}

internal sealed record DatedPlan(DateOnly Start, DayPlan Plan);

internal sealed partial class DiaryStore
{
    private const string PlanPrefix = "day_plan_";
    private const string WaterUnitKey = "water_unit";
    private const string SplitKey = "macro_split";
    internal Func<DateOnly> PlanDay { get; init; } = static () => DateOnly.FromDateTime(DateTime.Today);

    private static int? PlanNumber(SqliteConnection db, SqliteTransaction? transaction, string key)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT value FROM settings WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() switch
        {
            null => null,
            long n when n is >= 0 and <= 9999 => (int)n,
            double d when d is >= 0 and <= 9999 && d == Math.Truncate(d) => (int)d,
            _ => throw new InvalidDataException("Invalid saved target preferences.")
        };
    }

    private static WaterUnit ReadWaterUnit(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        var unit = (WaterUnit)(PlanNumber(db, transaction, WaterUnitKey) ?? 0);
        return Enum.IsDefined(unit) ? unit : throw new InvalidDataException("Unknown water unit.");
    }

    internal void SaveWaterUnit(WaterUnit unit)
    {
        if (!Enum.IsDefined(unit)) throw new ArgumentOutOfRangeException(nameof(unit));
        SaveNumberSetting(WaterUnitKey, (int)unit);
    }

    private static MacroSplit? ReadSplit(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        if (PlanNumber(db, transaction, SplitKey) is not int code) return null;
        var split = new MacroSplit(code / 100, code % 100);
        return split.IsValid ? split : throw new InvalidDataException("Invalid macro percentages.");
    }

    private static DayPlan CurrentPlan(SqliteConnection db, SqliteTransaction? tx) =>
        new(DiaryTargets.Read(db, tx), ReadWaterGoal(db, tx), ReadSplit(db, tx),
            ReadBodySettings(db, tx).TargetKg, ReadPersonalGoals(db, tx).Goal);

    private static (DatedPlan? Active, DatedPlan? Upcoming) LatestPlans(SqliteConnection db, SqliteTransaction tx, DateOnly today)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT key,value FROM settings WHERE key GLOB 'day_plan_*' ORDER BY key DESC LIMIT 2;";
        using var rows = cmd.ExecuteReader();
        if (!rows.Read()) return (null, null);
        var last = DecodePlan(rows);
        if (last.Plan.Scheduled && last.Start.DayNumber == today.DayNumber + 1 && rows.Read())
        {
            var previous = DecodePlan(rows);
            if (previous.Start <= today) return (previous, last);
        }
        return (last, null);
    }

    private static DateOnly? UpcomingTargetDay(SqliteConnection db, SqliteTransaction tx, DateOnly today) =>
        LatestPlans(db, tx, today).Upcoming?.Start;

    internal DateOnly? ReadUpcomingTargetDay()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return UpcomingTargetDay(db, tx, PlanDay());
    }

    // The configured default may already be tomorrow's. Keep week and date
    // overrides separate when comparing a new weight against today's profile.
    internal static DayPlan CurrentEffectivePlan(SqliteConnection db, SqliteTransaction tx, DateOnly today) =>
        ScheduleFor(db, tx, today, today)(today).Profile with { Reason = default, Scheduled = false };

    // The value and its history are committed together. A Windows transfer carries absolute
    // targets only and cannot silently retain a percentage link to different numbers.
    private void RecordPlan(SqliteConnection db, SqliteTransaction tx, DayPlan before, TargetChange reason,
        bool absolute = false, bool startTomorrow = false)
    {
        var after = CurrentPlan(db, tx);
        if (absolute && before.Targets != after.Targets && after.Split is not null)
        {
            WriteNumberSetting(db, tx, SplitKey, null);
            after = after with { Split = null };
        }
        if (before == after) return;
        bool nutritionChanged = before.Targets != after.Targets || before.Split != after.Split;
        if (nutritionChanged)
        {
            WriteNotice(db, tx, null);
            // A new absolute set of values is a manual override, including Windows imports.
            if (absolute && (ReadAdjustment(db, tx) is not null || ReadPersonalGoals(db, tx).UseEstimates))
                WriteNumberSetting(db, tx, AdjustmentKey, (int)TargetAdjustmentMode.Fixed);
        }
        if (!after.IsValid) throw new InvalidOperationException("Review the calorie and macro targets together.");
        var today = PlanDay();
        var (active, upcoming) = LatestPlans(db, tx, today);
        if (active?.Start > today || upcoming != null && (upcoming.Plan with { Reason = default, Scheduled = false }) != before)
            throw new InvalidOperationException("A later plan already exists. Check your device date before changing targets.");
        bool schedule = nutritionChanged && startTomorrow &&
            reason is TargetChange.ReviewedWeight or TargetChange.AutomaticWeight;
        if (schedule && today == DateOnly.MaxValue)
            throw new InvalidOperationException("Check your device date before scheduling tomorrow’s targets.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO settings(key,value) VALUES ($key,$json)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        var key = cmd.Parameters.Add("$key", SqliteType.Text);
        var json = cmd.Parameters.Add("$json", SqliteType.Text);
        // Pre-history upgrades have no trustworthy original start date.
        if (active is null && (before != default || schedule)) Save(DateOnly.MinValue, before);
        var current = active?.Plan ?? before;
        bool deferNutrition = schedule || upcoming != null && !nutritionChanged;
        var immediate = deferNutrition ? after with { Targets = current.Targets, Split = current.Split } : after;
        if (immediate != (current with { Reason = default, Scheduled = false }))
        {
            // Water and goal changes apply today and tomorrow, preserving the
            // source of any calorie change already made today.
            var cause = schedule ? TargetChange.Profile : reason;
            if (immediate.Targets == current.Targets && immediate.Split == current.Split &&
                active?.Start == today && current.Reason is not (TargetChange.Earlier or TargetChange.Water or TargetChange.Profile))
                cause = current.Reason;
            Save(today, immediate with { Reason = cause });
        }
        if (deferNutrition && (after.Targets != current.Targets || after.Split != current.Split))
        {
            Save(today.AddDays(1), after with { Reason = schedule ? reason : upcoming!.Plan.Reason, Scheduled = true });
        }
        else if (upcoming != null)
        {
            // An explicit edit supersedes a pending estimate. Returning to
            // today's values removes the change without adding a history row.
            cmd.CommandText = "DELETE FROM settings WHERE key = $key;";
            cmd.Parameters.Remove(json);
            key.Value = PlanPrefix + DayKey(upcoming.Start);
            cmd.ExecuteNonQuery();
        }

        void Save(DateOnly day, DayPlan plan)
        {
            key.Value = PlanPrefix + DayKey(day);
            json.Value = JsonSerializer.Serialize(plan, DiaryJsonContext.Default.DayPlan);
            cmd.ExecuteNonQuery();
        }
    }

    private static DatedPlan DecodePlan(SqliteDataReader row)
    {
        return new(ReadDayKey(row.GetString(0)[PlanPrefix.Length..]), DecodePlanValue(row.GetValue(1)));
    }

    private static DayPlan DecodePlanValue(object value)
    {
        try
        {
            if (value is string text && text.Length <= 2048 && text.StartsWith('{')
                && JsonSerializer.Deserialize(text, DiaryJsonContext.Default.DayPlan) is { IsValid: true } plan)
                return plan;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid target history.", error); }
        throw new InvalidDataException("Invalid target history.");
    }

    // Fetch only the active plan at the start of a range and changes within it.
    // Existing undated diaries retain their first known plan for earlier days.
    private static Func<DateOnly, DayPlan> PlansFor(SqliteConnection db, SqliteTransaction tx, DateOnly start, DateOnly end)
    {
        var schedule = ScheduleFor(db, tx, start, end);
        return day => schedule(day).Effective;
    }

    private static Func<DateOnly, TargetDate> ScheduleFor(SqliteConnection db, SqliteTransaction tx, DateOnly start, DateOnly end)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT key,value FROM settings WHERE key BETWEEN
                COALESCE((SELECT MAX(key) FROM settings WHERE key BETWEEN $low AND $start), $low)
                AND $end ORDER BY key;
            """;
        cmd.Parameters.AddWithValue("$low", PlanPrefix + DayKey(DateOnly.MinValue));
        cmd.Parameters.AddWithValue("$start", PlanPrefix + DayKey(start));
        cmd.Parameters.AddWithValue("$end", PlanPrefix + DayKey(end));
        List<DatedPlan> plans = [];
        using (var rows = cmd.ExecuteReader())
            while (rows.Read()) plans.Add(DecodePlan(rows));
        if (plans.Count == 0)
        {
            cmd.CommandText = "SELECT key,value FROM settings WHERE key >= $low AND key GLOB 'day_plan_*' ORDER BY key LIMIT 1;";
            using (var rows = cmd.ExecuteReader())
                if (rows.Read()) plans.Add(DecodePlan(rows));
        }
        if (plans.Count == 0)
            plans.Add(new(DateOnly.MinValue, new DayPlan(DiaryTargets.Read(db, tx), ReadWaterGoal(db, tx))));
        var custom = ReadWeekTargets(db, tx, start, end);
        var dates = ReadDateTargets(db, tx, start, end);
        return date =>
        {
            var baseline = (plans.LastOrDefault(row => row.Start <= date) ?? plans[0]).Plan;
            var week = custom.FirstOrDefault(w => w.Period.First <= date && date <= w.Period.Last);
            return new TargetDate(date, baseline, week, dates.TryGetValue(date, out var value) ? value : null);
        };
    }

    private static DayPlan PlanFor(SqliteConnection db, SqliteTransaction tx, DateOnly day) =>
        PlansFor(db, tx, day, day)(day);

    internal IReadOnlyList<DatedPlan> ReadPlanHistory(DateOnly? before = null)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT key,value FROM settings WHERE key GLOB 'day_plan_*' AND key < $before ORDER BY key DESC LIMIT 31;";
        cmd.Parameters.AddWithValue("$before", PlanPrefix + (before is DateOnly date ? DayKey(date) : ":"));
        var result = new List<DatedPlan>();
        using (var rows = cmd.ExecuteReader())
            while (rows.Read()) result.Add(DecodePlan(rows));
        if (before is null && result.Count == 0 && CurrentPlan(db, null) is var original && original != default)
            result.Add(new(DateOnly.MinValue, original));
        return result;
    }

    private static int ValidateHistory(SqliteConnection db, DayPlan current, TargetNotice? notice)
    {
        if (!current.IsValid) throw new InvalidDataException("The saved plan is inconsistent.");
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT key,value FROM settings WHERE key GLOB 'day_plan_*' ORDER BY key DESC;";
        using var rows = cmd.ExecuteReader();
        int count = 0;
        bool matched = notice is null;
        bool needsBaseline = false;
        while (rows.Read())
        {
            var item = DecodePlan(rows);
            needsBaseline = item.Plan.Scheduled;
            if (notice is not null && item.Start == notice.Day && item.Plan.Reason == notice.Reason &&
                current.Targets == notice.After && current.Split == notice.Split &&
                item.Plan.Targets == notice.After && item.Plan.Split == notice.Split)
                matched = true;
            if (count++ == 0 && (item.Plan with { Reason = default, Scheduled = false }) != current)
                throw new InvalidDataException("Target history does not match the saved plan.");
        }
        if (needsBaseline) throw new InvalidDataException("A scheduled update is missing its earlier plan.");
        if (!matched) throw new InvalidDataException("The automatic target update does not match target history.");
        return count;
    }
}
