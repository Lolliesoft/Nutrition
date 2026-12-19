namespace CalorieContext.Mobile;

internal enum GoalMark { NoGoal, Missing, Below, At, Above }

internal sealed record GoalCell(DateOnly Day, double? Amount, double? Target, string Detail)
{
    internal GoalMark Mark => Target is not > 0 ? GoalMark.NoGoal : Amount is null ? GoalMark.Missing
        : Amount < Target ? GoalMark.Below : Amount > Target ? GoalMark.Above : GoalMark.At;

    internal string Symbol => Mark switch
    {
        GoalMark.Below => "↓", GoalMark.At => "=", GoalMark.Above => "↑", GoalMark.NoGoal => "·", _ => "—"
    };

    internal static GoalCell Create(DateOnly date, double? amount, double? target, Func<double, string> format,
        string empty = "No data") => new(date, amount, target,
            (amount.HasValue ? format(amount.Value) : empty) + (target is > 0 ? $" / {format(target.Value)}" : " · No goal"));
}

internal sealed record GoalRow(string Name, GoalCell[] Cells, HealthMeasure? Metric = null)
{
    internal int Compared => Cells.Count(c => c.Mark is GoalMark.At or GoalMark.Above or GoalMark.Below);
    internal int Reached => Cells.Count(c => c.Mark is GoalMark.At or GoalMark.Above);

    internal static GoalRow[] Create(DiaryWeek week, ActivityWeek? activity) =>
        Create(week.Days, week.Water, week.Unit, activity);

    internal static GoalRow[] Create(IReadOnlyList<TrendDay> days, IReadOnlyList<WaterDayTotal> totals,
        WaterUnit unit, ActivityWeek? activity)
    {
        GoalRow Food(string name, string unit, Func<TrendDay, LoggedNutrient> read, Func<DiaryTargets, double?> target) =>
            new(name, days.Select(day =>
            {
                var logged = read(day);
                double? amount = logged is { EntryCount: > 0, IsComplete: true } ? logged.Subtotal : null;
                return GoalCell.Create(day.Date, amount, target(day.Plan.Targets), n => $"{n:0.##} {unit}",
                    day.HasEntries ? "Incomplete" : "No food");
            }).ToArray());

        var water = totals.ToDictionary(w => w.Day, w => w.Millilitres);
        var rows = new List<GoalRow>
        {
            Food("Calories", "kcal", d => d.Calories, t => t.Calories),
            Food("Protein", "g", d => d.Protein, t => t.Protein),
            Food("Carbs", "g", d => d.Carbs, t => t.Carbs),
            Food("Fat", "g", d => d.Fat, t => t.Fat),
            new("Water", days.Select(d => GoalCell.Create(d.Date,
                water.TryGetValue(d.Date, out var ml) ? ml : null, d.Plan.Water, n => unit.Format((long)n))).ToArray())
        };
        if (activity != null)
        {
            foreach (var series in activity.Series.Where(s => HealthMeasureInfo.Dashboard.Any(t => t.Metric == s.Metric)))
            {
                var metric = series.Metric;
                var byDate = series.Days.ToDictionary(day => day.Date, day => day.Reading);
                var name = metric == HealthMeasure.ActiveEnergy ? "Active kcal" : ConnectedOverview.Info(metric).Name;
                rows.Add(new(name, days.Select(d =>
                {
                    var read = byDate.GetValueOrDefault(d.Date);
                    return GoalCell.Create(d.Date, read?.Value?.Number, activity.Goals.Goal(d.Date, metric),
                        n => ActivityGoals.Format(metric, n), read?.State == HealthReadState.Failed ? "Read failed" : "No data");
                }).ToArray(), metric));
            }
        }
        return rows.ToArray();
    }
}

internal readonly record struct GoalWindow(DateOnly End, bool FourWeeks)
{
    internal int Count => FourWeeks ? 4 : 1;
    internal DateOnly First => End.AddDays(1 - 7 * Count);
    internal string Label => FourWeeks
        ? First.ToString(First.Year == End.Year ? "MMM d" : "MMM d, yyyy") + $" – {End:MMM d, yyyy}"
        : DiaryWeek.FormatRange(End);

    internal static GoalWindow Ending(DateOnly date, bool fourWeeks) =>
        new(DateOnly.FromDayNumber(Math.Max(date.DayNumber, fourWeeks ? 27 : 6)), fourWeeks);

    internal GoalWindow Shift(int direction, DateOnly today)
    {
        var next = DiaryWeek.Shift(End, direction * Count);
        return Ending(next > today ? today : next, FourWeeks);
    }

    internal static GoalRow[] Combine(DiaryWeek[] weeks, ActivityWeek? activity) =>
        weeks.SelectMany(w => GoalRow.Create(w, activity)).GroupBy(r => r.Name)
            .Select(group => new GoalRow(group.Key, group.SelectMany(r => r.Cells).ToArray())).ToArray();
}

internal sealed partial class DiaryStore
{
    internal DiaryWeek[] ReadGoalWindow(GoalWindow window)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return Enumerable.Range(0, window.Count)
            .Select(i => ReadWeek(db, tx, window.First.AddDays(i * 7 + 6))).ToArray();
    }
}
