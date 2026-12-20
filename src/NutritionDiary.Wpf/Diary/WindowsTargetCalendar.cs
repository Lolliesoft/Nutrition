using System.Globalization;
using System.IO;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed record CalendarDay(DateOnly Date, ScheduledValues Profile, ScheduledTarget? Week, ScheduledTarget? Day)
{
    internal ScheduledValues Effective
    {
        get
        {
            var baseline = Week?.Values.Over(Profile) ?? Profile;
            return Day?.Values.Over(baseline) ?? baseline;
        }
    }

    internal string NutritionSource => Day?.Values.Targets.Any == true ? "Day" : Week?.Values.Targets.Any == true ? "Week" : "Profile";
    internal string WaterSource => Day?.Values.Water != null ? "Day" : Week?.Values.Water != null ? "Week" : "Profile";

    internal double? Goal(string key, Func<string, double?> other) => key switch
    {
        DiaryTargetTransfer.CaloriesKey => Effective.Targets.Calories,
        DiaryTargetTransfer.ProteinKey => Effective.Targets.Protein,
        DiaryTargetTransfer.CarbsKey => Effective.Targets.Carbs,
        DiaryTargetTransfer.FatKey => Effective.Targets.Fat,
        "water_target" when WaterSource != "Profile" => WaterDiaryTransfer.Cups(Effective.Water!.Value),
        _ => other(key)
    };
}

internal sealed record CalendarLog(ScheduledMacros Totals, long Entries);
internal sealed record CalendarReading(CalendarDay Plan, CalendarLog? Logged, CalendarLog? Draft, long? Water)
{
    public DateOnly Date => Plan.Date;
    internal double? Target => Plan.Effective.Targets.Calories;
    internal double? Actual => Logged?.Totals.Calories;
    public string DayText => Date.ToString("ddd, MMM d");
    public string GoalText => Format(Target);
    public string LoggedText => Format(Actual);
    public string DraftText => Format(Draft?.Totals.Calories);
    public string WaterText => $"{Format(Water)} / {Format(Plan.Effective.Water)}";
    internal static string Format(double? value) => value is double n && double.IsFinite(n) ? n.ToString("#,##0.##") : "—";
    internal (double? Value, double? Target) Measure(int metric) => metric switch
    {
        0 => (Actual, Target),
        1 => (Logged?.Totals.Protein, Plan.Effective.Targets.Protein),
        2 => (Logged?.Totals.Carbs, Plan.Effective.Targets.Carbs),
        3 => (Logged?.Totals.Fat, Plan.Effective.Targets.Fat),
        4 => (Water, Plan.Effective.Water),
        _ => throw new ArgumentOutOfRangeException(nameof(metric))
    };
}

internal sealed record CalendarWeek(CalendarReading[] Days)
{
    public DateOnly Start => Days[0].Date;
    public DateOnly End => Days[^1].Date;
    public string Period => $"{Start:MMM d} – {End:MMM d, yyyy}";
    internal int LoggedDays => Days.Count(d => d.Logged != null);
    internal bool HasDrafts => Days.Any(d => d.Draft != null);
    internal double? Budget => Days.All(d => d.Target.HasValue) ? EnergyBalance.Known(Days.Sum(d => d.Target!.Value)) : null;
    internal double? Logged => Days.Any(d => d.Logged != null && !d.Actual.HasValue) ? null :
        EnergyBalance.Known(Days.Sum(d => d.Actual ?? 0));
    internal double? Planned => Days.Any(d => d.Draft is { Totals.Calories: null }) ? null :
        EnergyBalance.Known(Days.Sum(d => d.Draft?.Totals.Calories ?? 0));
    internal double? Balance => Budget - Logged;
    internal double? Projection => Balance - Planned;
    internal static string BalanceText(double? value) => value is double n && double.IsFinite(n)
        ? $"{CalendarReading.Format(Math.Abs(n))} kcal {(n < 0 ? "over" : "left")}" : "Incomplete data";

    internal (int Met, int Count) Results(int metric)
    {
        int met = 0, count = 0;
        foreach (var day in Days)
        {
            var (amount, target) = day.Measure(metric);
            if (amount == null || target == null) continue;
            count++;
            if (metric == 0 ? amount <= target : amount >= target) met++;
        }
        return (met, count);
    }
}

internal sealed record TargetSnapshot(CalendarDay Selected, CalendarDay[] Month, ScheduledTarget[] Templates,
    CalendarWeek[] Weeks)
{
    internal CalendarWeek Current => Weeks[0];
    internal CalendarRevision? LastChange { get; init; }
}

// Calendar reads are bounded: resolve the month, twelve weeks of history and
// both sides of the budget in one consistent SQLite snapshot.
internal static class WindowsTargetCalendar
{
    internal static readonly string[] Metrics = ["Calories", "Protein", "Carbs", "Fat", "Water"];
    internal static ScheduledValues Profile(SqliteTransaction tx)
    {
        var targets = DiaryTargetStorage.Read(tx.Connection!, tx);
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM settings WHERE key='water_target'";
        var cups = cmd.ExecuteScalar();
        double ml = cups is null ? 0 : Convert.ToDouble(cups, CultureInfo.InvariantCulture) * WaterDiaryTransfer.MillilitresPerCup;
        return new(new(targets.Calories, targets.Protein, targets.Carbs, targets.Fat),
            ml is >= 0.5 and <= int.MaxValue ? (int)Math.Round(ml, MidpointRounding.AwayFromZero) : null);
    }

    internal static CalendarDay ForDate(SqliteConnection db, DateOnly date)
    {
        using var tx = db.BeginTransaction(deferred: true);
        var records = TargetCalendarStorage.Read(tx, date, date, true, false);
        return new(date, Profile(tx), records.SingleOrDefault(t => t.Week), records.SingleOrDefault(t => !t.Week));
    }

    // The diary refreshes on every log. Read just one week, without templates, drafts or history.
    internal static CalendarWeek DiaryWeek(SqliteConnection db, DateOnly date)
    {
        using var tx = db.BeginTransaction(deferred: true);
        var records = TargetCalendarStorage.Read(tx, DateOnly.FromDayNumber(Math.Max(0, date.DayNumber - 6)),
            DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, date.DayNumber + 6)), true, false);
        var custom = records.SingleOrDefault(t => t.Week && t.Start <= date && t.End >= date);
        var start = custom?.Start ?? date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
        if (start.DayNumber > DateOnly.MaxValue.DayNumber - 6) start = DateOnly.MaxValue.AddDays(-6);
        var logs = ReadLogs(tx, start, start.AddDays(6), false);
        var profile = Profile(tx);
        return new(Enumerable.Range(0, 7).Select(i =>
        {
            var day = start.AddDays(i);
            var plan = new CalendarDay(day, profile, records.SingleOrDefault(t => t.Week && t.Start <= day && t.End >= day),
                records.SingleOrDefault(t => !t.Week && t.Start == day));
            return new CalendarReading(plan, logs.GetValueOrDefault(day), null, null);
        }).ToArray());
    }

    internal static NutritionComparison MonthReport(SqliteConnection db, DateOnly selected, DateOnly today) =>
        NutritionReport(db, MonthWindow.For(selected, today));

    internal static NutritionComparison NutritionReport(SqliteConnection db, MonthWindow window)
    {
        window.Validate();
        using var tx = db.BeginTransaction(deferred: true);
        var records = TargetCalendarStorage.Read(tx, window.Start, window.End, true, false);
        var profile = Profile(tx);
        ScheduledValues Plan(DateOnly day) => new CalendarDay(day, profile,
            records.SingleOrDefault(t => t.Week && t.Start <= day && t.End >= day),
            records.SingleOrDefault(t => !t.Week && t.Start == day)).Effective;
        var water = window.Ranges().SelectMany(r => DiaryWaterStorage.ReadRange(tx, r.First, r.Last))
            .ToDictionary(d => d.Day, d => (long)d.Millilitres);
        return MonthlyFoodStorage.Read(tx, window, false, Plan, water);
    }

    internal static TargetSnapshot Snapshot(SqliteConnection db, DateOnly date, DateOnly? periodStart = null)
    {
        using var tx = db.BeginTransaction(deferred: true);
        var month = new DateOnly(date.Year, date.Month, 1);
        int count = DateTime.DaysInMonth(date.Year, date.Month);
        DateOnly Shift(int amount) => DateOnly.FromDayNumber(Math.Clamp(date.DayNumber + amount, 0, DateOnly.MaxValue.DayNumber));
        var records = TargetCalendarStorage.Read(tx, Shift(-83), Shift(31), true, true);
        var profile = Profile(tx);
        var weeks = new Dictionary<DateOnly, ScheduledTarget>();
        var days = new Dictionary<DateOnly, ScheduledTarget>();
        foreach (var item in records)
            if (item.Start is DateOnly start)
                for (int i = 0; i < (item.Week ? 7 : 1); i++)
                    (item.Week ? weeks : days).Add(start.AddDays(i), item);
        CalendarDay Plan(DateOnly day) => new(day, profile, weeks.GetValueOrDefault(day), days.GetValueOrDefault(day));
        var selected = Plan(date);
        if (periodStart is DateOnly beginning && (date < beginning || date.DayNumber - beginning.DayNumber > 6))
            throw new ArgumentException("The selected date is outside the requested week.");
        var anchor = periodStart ?? selected.Week?.Start ?? Shift(-(((int)date.DayOfWeek + 6) % 7));
        if (anchor.DayNumber > DateOnly.MaxValue.DayNumber - 6) anchor = DateOnly.MaxValue.AddDays(-6);
        int length = Math.Min(12, anchor.DayNumber / 7 + 1);
        var first = anchor.AddDays(-7 * (length - 1));
        var last = anchor.AddDays(6);
        var actual = ReadLogs(tx, first, last, false);
        var drafts = ReadLogs(tx, first, last, true);
        var water = DiaryWaterStorage.ReadRange(tx, first, last).ToDictionary(w => w.Day, w => (long?)w.Millilitres);
        CalendarReading Read(DateOnly day) => new(Plan(day), actual.GetValueOrDefault(day),
            drafts.GetValueOrDefault(day), water.GetValueOrDefault(day));
        return new(selected, Enumerable.Range(0, count).Select(i => Plan(month.AddDays(i))).ToArray(),
            records.Where(t => t.Template != null).OrderBy(t => t.Template, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            Enumerable.Range(0, length).Select(i => new CalendarWeek(Enumerable.Range(0, 7)
                .Select(j => Read(anchor.AddDays(j - i * 7))).ToArray())).ToArray())
            { LastChange = CalendarEdits.ReadUndo(tx) };
    }

    private static Dictionary<DateOnly, CalendarLog> ReadLogs(SqliteTransaction tx, DateOnly first, DateOnly last, bool drafts)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        string table = drafts ? WindowsMealDraftStorage.Table : "entries";
        string totals = string.Join(", ", new[] { "calories", "protein", "carbs", "fat" }
            .Select(field => $"CASE WHEN count({field})=count(*) AND min({field})>=0 THEN sum({field}) END"));
        cmd.CommandText = $"SELECT day,count(*),{totals} FROM {table} WHERE day BETWEEN $first AND $last GROUP BY day";
        cmd.Parameters.AddWithValue("$first", ReportRange.Key(first));
        cmd.Parameters.AddWithValue("$last", ReportRange.Key(last));
        using var rows = cmd.ExecuteReader();
        double? Number(int index) => rows.IsDBNull(index) ? null : EnergyBalance.Known(rows.GetDouble(index));
        var logs = new Dictionary<DateOnly, CalendarLog>();
        while (rows.Read())
        {
            var day = DateOnly.ParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            logs.Add(day, new(new(Number(2), Number(3), Number(4), Number(5)), rows.GetInt64(1)));
        }
        return logs;
    }

    internal static void Save(SqliteConnection db, ScheduledTarget candidate, ScheduledTarget? expected,
        bool remove, DateOnly today)
    {
        ScheduledTarget.Validate([candidate], DateOnly.MinValue, DateOnly.MaxValue);
        if (candidate.Start is DateOnly date)
        {
            var change = CalendarEdits.Plan(db, date, candidate.Week, remove ? null : candidate.Values, 1, 1, today);
            if (change.Ranges[0].Items.SingleOrDefault(t => t.Start == date && t.Week == candidate.Week) != expected)
                throw new InvalidOperationException("Targets changed. Reopen the calendar before saving.");
            change.Commit(db, today);
            return;
        }
        using var tx = db.BeginTransaction();
        var values = TargetCalendarStorage.Read(tx, today, today, false, true);
        var existing = values.FirstOrDefault(t => string.Equals(t.Template, candidate.Template, StringComparison.OrdinalIgnoreCase));
        if (existing != expected || remove && existing == null)
            throw new InvalidOperationException("Targets changed. Reopen the calendar before saving.");
        TargetCalendarStorage.Write(tx, existing ?? candidate, remove ? null : candidate.Values);
        tx.Commit();
    }
}
