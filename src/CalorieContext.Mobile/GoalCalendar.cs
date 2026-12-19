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

internal sealed record GoalRow(string Name, GoalCell[] Cells)
{
    internal int Compared => Cells.Count(c => c.Mark is GoalMark.At or GoalMark.Above or GoalMark.Below);
    internal int Reached => Cells.Count(c => c.Mark is GoalMark.At or GoalMark.Above);

    internal static GoalRow[] Create(DiaryWeek week, ActivityWeek? activity)
    {
        GoalRow Food(string name, string unit, Func<TrendDay, LoggedNutrient> read, Func<DiaryTargets, double?> target) =>
            new(name, week.Days.Select(day =>
            {
                var logged = read(day);
                double? amount = logged is { EntryCount: > 0, IsComplete: true } ? logged.Subtotal : null;
                return GoalCell.Create(day.Date, amount, target(day.Plan.Targets), n => $"{n:0.##} {unit}",
                    day.HasEntries ? "Incomplete" : "No food");
            }).ToArray());

        var water = week.Water.ToDictionary(w => w.Day, w => w.Millilitres);
        var rows = new List<GoalRow>
        {
            Food("Calories", "kcal", d => d.Calories, t => t.Calories),
            Food("Protein", "g", d => d.Protein, t => t.Protein),
            Food("Carbs", "g", d => d.Carbs, t => t.Carbs),
            Food("Fat", "g", d => d.Fat, t => t.Fat),
            new("Water", week.Days.Select(d => GoalCell.Create(d.Date,
                water.TryGetValue(d.Date, out var ml) ? ml : null, d.Plan.Water, n => week.Unit.Format((long)n))).ToArray())
        };
        if (activity != null)
        {
            foreach (var series in activity.Series.Where(s => HealthMeasureInfo.Dashboard.Any(t => t.Metric == s.Metric)))
            {
                var metric = series.Metric;
                var byDate = series.Days.ToDictionary(day => day.Date, day => day.Reading);
                var name = metric == HealthMeasure.ActiveEnergy ? "Active kcal" : ConnectedOverview.Info(metric).Name;
                rows.Add(new(name, week.Days.Select(d =>
                {
                    var read = byDate.GetValueOrDefault(d.Date);
                    return GoalCell.Create(d.Date, read?.Value?.Number, activity.Goals.Goal(d.Date, metric),
                        n => ActivityGoals.Format(metric, n), read?.State == HealthReadState.Failed ? "Read failed" : "No data");
                }).ToArray()));
            }
        }
        return rows.ToArray();
    }
}
