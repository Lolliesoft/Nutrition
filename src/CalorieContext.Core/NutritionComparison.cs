namespace CalorieContext.Core;

public readonly record struct MonthWindow(DateOnly Start, DateOnly End, DateOnly? Previous, DateOnly? PreviousEnd)
{
    public static MonthWindow For(DateOnly selected, DateOnly today)
    {
        var start = new DateOnly(selected.Year, selected.Month, 1);
        var end = new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
        DateOnly? previous = start == DateOnly.MinValue ? null : start.AddMonths(-1);
        DateOnly? previousEnd = previous == null ? null : start.AddDays(-1);
        if (today >= start && today < end)
        {
            end = today;
            if (previousEnd is { } last && today.Day < last.Day)
                previousEnd = previous!.Value.AddDays(today.Day - 1);
        }
        return new(start, end, previous, previousEnd);
    }

    public string Period => $"{Start:MMM d} – {End:MMM d, yyyy}";
    public string Against => Previous == null ? "No earlier month" : $"Compared with {Previous:MMM d} – {PreviousEnd:MMM d, yyyy}";
}

public sealed record NutritionDate(DateOnly Date, ScheduledMacros? Logged, ScheduledMacros? Plan, bool Saved,
    ScheduledValues Goal, long? Water)
{
    public string Source => Saved ? "Saved" : Plan != null ? "Draft" : "—";
}

public sealed record NutritionComparisonRow(string Name, string Unit, int LoggedDays, double? Logged,
    int PreviousDays, double? Previous, int TargetDays, double? MeanTarget, double? TowardTarget,
    int Pairs, double? Plan, double? Actual, int Above, int Below)
{
    public static string Number(double? n) => n is double value && double.IsFinite(value) ? value.ToString("#,##0.#") : "—";
    public static string Delta(double? change)
    {
        if (change is not double d || !double.IsFinite(d)) return "—";
        double rounded = Math.Round(d, 1, MidpointRounding.AwayFromZero);
        return rounded == 0 ? "0" : (rounded < 0 ? "−" : "+") + Number(Math.Abs(rounded));
    }

    public string Measure => $"{Name} ({Unit})";
    public string Pattern => Pairs == 0 ? "No paired days" : Pairs < 3 ? "Fewer than 3 days" :
        Above * 3 >= Pairs * 2 ? $"Higher on {Above}/{Pairs}" :
        Below * 3 >= Pairs * 2 ? $"Lower on {Below}/{Pairs}" :
        (Pairs - Above - Below) * 3 >= Pairs * 2 ? $"Matched on {Pairs - Above - Below}/{Pairs}" : "Mixed";
}

public sealed record ComparisonTable(string Title, string Note, string[] Headers, int[] Widths, string[][] Rows);

public sealed record NutritionComparison(MonthWindow Window, NutritionComparisonRow[] Metrics, NutritionDate[] Days)
{
    public static NutritionComparison Create(MonthWindow window, IReadOnlyList<NutritionDate> readings)
    {
        var current = readings.Where(d => d.Date >= window.Start && d.Date <= window.End).OrderBy(d => d.Date).ToArray();
        var previous = readings.Where(d => d.Date >= window.Previous && d.Date <= window.PreviousEnd).ToArray();
        NutritionComparisonRow Compare(string name, string unit, Func<ScheduledMacros, double?>? read)
        {
            double? Logged(NutritionDate day) => read == null ? day.Water : day.Logged == null ? null : read(day.Logged);
            double? Goal(NutritionDate day) => read == null ? day.Goal.Water : read(day.Goal.Targets);
            var logged = current.Where(d => Logged(d) != null).ToArray();
            var earlier = previous.Where(d => Logged(d) != null).ToArray();
            var goals = logged.Where(d => Goal(d) != null).ToArray();
            var paired = logged.Where(d => d.Plan != null && read?.Invoke(d.Plan) != null)
                .Select(d => (Plan: read!(d.Plan!)!.Value, Actual: Logged(d)!.Value)).ToArray();
            int above = 0, below = 0;
            foreach (var pair in paired)
            {
                double diff = Math.Round(pair.Actual - pair.Plan, 1, MidpointRounding.AwayFromZero);
                if (diff > 0) above++;
                if (diff < 0) below++;
            }
            return new(name, unit, logged.Length, logged.Average(Logged), earlier.Length, earlier.Average(Logged),
                goals.Length, goals.Average(Goal), goals.Average(Logged), paired.Length,
                paired.Average(p => (double?)p.Plan), paired.Average(p => (double?)p.Actual), above, below);
        }

        return new(window, [
            Compare("Calories", "kcal", m => m.Calories), Compare("Protein", "g", m => m.Protein),
            Compare("Carbs", "g", m => m.Carbs), Compare("Fat", "g", m => m.Fat),
            Compare("Water", "mL", null)], current);
    }

    public ComparisonTable[] Tables()
    {
        static string N(double? value) => NutritionComparisonRow.Number(value);
        static string Change(double? value) => NutritionComparisonRow.Delta(value);
        static string Mean(double? n, int count) => count == 0 ? "—" : $"{N(n)} ({count})";
        int saved = Days.Count(d => d.Saved);
        int draft = Days.Count(d => !d.Saved && d.Plan != null);
        var daily = Days.Where(d => d.Logged != null || d.Plan != null || d.Water != null).ToArray();
        return [
            new("Daily averages", "Complete logged days in parentheses. Change is the current average minus the previous average. A dash means data is missing or incomplete.",
                ["Measure", "Selected", "Previous", "Change"], [139, 137, 137, 115],
                Metrics.Select(m => new[] { m.Measure, Mean(m.Logged, m.LoggedDays), Mean(m.Previous, m.PreviousDays), Change(m.Logged - m.Previous) }).ToArray()),
            new("Planned vs. logged", $"Saved plans on {saved} days and live drafts on {draft}. Saved plans take priority. Averages use only days with both values. A pattern requires at least 3 days and agreement on two thirds of them.",
                ["Measure", "Plan", "Logged", "Gap", "Days", "Pattern"], [110, 77, 77, 73, 53, 138],
                Metrics.Take(4).Select(m => new[] { m.Measure, N(m.Plan), N(m.Actual), Change(m.Actual - m.Plan), $"{m.Pairs}", m.Pattern }).ToArray()),
            new("Daily targets", "Average logged amounts and targets on the same days. The gap is logged minus target, before activity adjustments.",
                ["Measure", "Target", "Logged", "Gap", "Days"], [140, 100, 104, 102, 82],
                Metrics.Select(m => new[] { m.Measure, N(m.MeanTarget), N(m.TowardTarget), Change(m.TowardTarget - m.MeanTarget), $"{m.TargetDays}" }).ToArray()),
            new("Daily detail", daily.Length == 0 ? "No food, meal plans or water recorded in the selected period." :
                "Energy in kcal and water in mL. Plans are separate from food logged. Live drafts can still change.",
                ["Date", "Plan type", "Plan", "Logged", "Target", "Water"], [80, 86, 90, 92, 91, 89],
                daily.Select(d => new[] { d.Date.ToString("MMM d"), d.Source, N(d.Plan?.Calories), N(d.Logged?.Calories),
                    N(d.Goal.Targets.Calories), N(d.Water) }).ToArray())
        ];
    }
}
