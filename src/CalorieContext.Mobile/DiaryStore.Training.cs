using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record TrainingSnapshot(TrainingReport Report, WaterUnit Unit, ActivityGoalHistory Goals,
    IReadOnlyDictionary<DateOnly, double?> Targets)
{
    internal TrainingPair[] Nutrition(TrainingPeriod period) => period.Nutrition(Unit.Symbol(), (double)Unit.Factor());
    internal IReadOnlyDictionary<DateOnly, SavedActivityDay> Saved { get; init; } = new Dictionary<DateOnly, SavedActivityDay>();

    internal string Adjustment(DateOnly date, DateOnly today, HealthRead? reading)
    {
        if (date < today && Goals.AllowanceChange(date) == null) return "No dated rule";
        if (Goals.On(date).Allowance is not { } rule) return "Off";
        if (Targets.GetValueOrDefault(date) is not > 0) return "No calorie target";
        if (rule.Estimate(reading, Saved.GetValueOrDefault(date)) is not int extra) return "Active energy unavailable";
        return $"+{extra:N0} kcal · {Targets[date] + extra:N0} kcal total";
    }
}

// Temporary permission-scoped measurements. Never blend daily energy with individual workouts.
internal sealed class TrainingReadings
{
    internal static readonly HealthMeasureInfo[] Measures = HealthMeasureInfo.All.Where(i => i.Metric is
        HealthMeasure.Steps or HealthMeasure.ActiveEnergy or HealthMeasure.HeartRate or HealthMeasure.Sleep).ToArray();
    private readonly Dictionary<(DateOnly, HealthMeasure), HealthRead> rows = new();

    internal void Add(DateOnly day, IEnumerable<HealthRead> readings)
    {
        foreach (var reading in readings) rows[(day, reading.Info.Metric)] = reading;
    }

    internal HealthRead? Reading(DateOnly date, HealthMeasure metric) => rows.GetValueOrDefault((date, metric));
    private double? Value(DateOnly date, HealthMeasure metric) =>
        Reading(date, metric) is { State: HealthReadState.Available, Value.Number: var n } && double.IsFinite(n) && n >= 0
            ? n : null;

    internal TrainingPair[] Compare(TrainingPeriod period) =>
    [
        period.Compare("Sleep · h", d => Value(d.Date, HealthMeasure.Sleep) / 3_600_000, "0.##"),
        period.Compare("Steps", d => Value(d.Date, HealthMeasure.Steps)),
        period.Compare("Active · kcal", d => Value(d.Date, HealthMeasure.ActiveEnergy) / 1000),
        period.Compare("Pulse · bpm", d => Value(d.Date, HealthMeasure.HeartRate))
    ];

    internal string Coverage(HealthMeasure metric)
    {
        var set = rows.Values.Where(r => r.Info.Metric == metric).ToArray();
        var available = set.Where(r => r is { State: HealthReadState.Available, Value: not null }).ToArray();
        var origins = available.SelectMany(r => r.Value!.Origins).Select(o => o.Name).Distinct().Order();
        var failed = set.Count(r => r.State == HealthReadState.Failed);
        return $"{available.Length} of {set.Length} days" + (failed > 0 ? $" · {failed} failed" : "") +
            (available.Length == 0 ? "" : " · " + string.Join(", ", origins));
    }
}

internal sealed partial class DiaryStore
{
    internal TrainingSnapshot ReadTraining(DateOnly end, int length)
    {
        var first = TrainingReport.Earliest(end, length);
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var entries = ReadWorkoutHistory(cmd, first, end).Entries;
        var sessions = entries.Select(e =>
            (e.Activity.Day, new TrainingSession(e.Name, e.Activity.Minutes, e.ActiveKcal,
                e.Source, e.Details?.Kind, e.Details?.AverageBpm)));
        var water = ReadWeekWater(db, tx, first, end).ToDictionary(e => e.Day, e => (long)e.Millilitres);
        var report = MonthlyFoodStorage.ReadTraining(tx, end, length, water, sessions);
        var plans = PlansFor(db, tx, first, end);
        return new(report, ReadWaterUnit(db, tx), ReadActivityHistory(cmd, first, end),
            report.Days.ToDictionary(d => d.Date, d => (double?)plans(d.Date).Targets.Calories))
        {
            Saved = entries.GroupBy(e => e.Activity.Day).ToDictionary(g => g.Key, g => SavedActivityDay.From(g.ToArray()))
        };
    }
}
