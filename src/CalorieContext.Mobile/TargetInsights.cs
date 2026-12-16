namespace CalorieContext.Mobile;

// Values are saved with Dashboard preferences.
internal enum DailyFocus { Off, Calories, Protein, Carbs, Fat, Water }

internal sealed record TargetComparison(string Name, string Averages, string Percent, string Coverage)
{
    internal static string? FocusText(DailyFocus focus, DiaryDaySummary day, WaterDay water, bool projected)
    {
        if (focus == DailyFocus.Off) return null;
        bool drink = focus == DailyFocus.Water;
        string label = (projected && !drink ? "Projected · " : "") + focus;
        var progress = focus switch
        {
            DailyFocus.Protein => day.Protein, DailyFocus.Carbs => day.Carbs, DailyFocus.Fat => day.Fat,
            DailyFocus.Water => new DiaryProgress(new(water.Millilitres, water.Entries.Count, water.Entries.Count), water.Goal),
            _ => day.Calories
        };
        if (!progress.HasTarget) return $"{label} · No target for this date";
        if (progress.Logged.EntryCount == 0) return $"{label} · Nothing logged";
        if (!progress.Logged.IsComplete || progress.Logged.Subtotal is not double total)
            return $"{label} · Data for {progress.Logged.KnownEntries} of {progress.Logged.EntryCount} {(progress.Logged.EntryCount == 1 ? "entry" : "entries")}";
        double goal = progress.Target!.Value;
        string percent = PercentText(total, goal);
        double difference = Math.Abs(goal - total);
        if (difference < 0.00001) return $"{label} · At target";
        string amount = drink ? water.Unit.Format((long)difference) :
            DiaryTargets.Format(difference, focus == DailyFocus.Calories ? "kcal" : "g");
        return $"{label} · {percent} · {amount} {(total > goal ? "over" : "left")}";
    }

    private static string PercentText(double actual, double goal)
    {
        double ratio = actual / goal;
        if (actual > 0 && ratio < 0.01) return "<1%";
        if (ratio > 9.99) return ">999%";
        return $"{ratio:P0}";
    }

    // Pair each day's complete value with that day's target. Both averages have the same denominator.
    internal static IReadOnlyList<TargetComparison> ForWeek(DiaryWeek week)
    {
        var rows = new List<TargetComparison>();
        Add("Calories", d => d.Calories, p => p.Targets.Calories, n => DiaryTargets.Format(n, "kcal"));
        Add("Protein", d => d.Protein, p => p.Targets.Protein, n => DiaryTargets.Format(n, "g"));
        Add("Carbs", d => d.Carbs, p => p.Targets.Carbs, n => DiaryTargets.Format(n, "g"));
        Add("Fat", d => d.Fat, p => p.Targets.Fat, n => DiaryTargets.Format(n, "g"));
        var amounts = week.Water.ToDictionary(item => item.Day, item => item.Millilitres);
        Add("Water", d => amounts.TryGetValue(d.Date, out long ml) ? new(ml, 1, 1) : default,
            p => p.Water, n => week.Unit.Format((long)Math.Round(n, MidpointRounding.AwayFromZero)));
        return rows;

        void Add(string name, Func<TrendDay, LoggedNutrient> read, Func<DayPlan, double?> target, Func<double, string> format)
        {
            double average = 0, goal = 0;
            int count = 0;
            foreach (var day in week.Days)
            {
                if (read(day) is not { EntryCount: > 0, IsComplete: true, Subtotal: double amount } ||
                    target(day.Plan) is not double reference || reference <= 0) continue;
                average += (amount - average) / ++count;
                goal += (reference - goal) / count;
            }
            if (count != 0)
                rows.Add(new(name, $"{format(average)} / {format(goal)}", PercentText(average, goal),
                    count == 1 ? "1 day" : $"{count} days"));
        }
    }
}
