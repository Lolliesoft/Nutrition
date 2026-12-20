namespace CalorieContext.Core;

public sealed record DailyGoal(PersonalGoal Goal, double? Amount, bool Logged)
{
    public bool? Success => Amount.HasValue ? Goal.Met(Amount.Value) : null;
    public double Fraction => Math.Clamp((Amount ?? 0) / Goal.Amount, 0, 1);
    public string Value => Amount is double n ? $"{n:0.###} {Goal.Nutrient.Unit}" : "—";
    public string Status => Amount is not double n ? (Logged ? "Incomplete" : "No food logged") :
        Goal.Maximum ? n <= Goal.Amount ? "Within limit" : $"{n - Goal.Amount:0.###} {Goal.Nutrient.Unit} over limit" :
        n >= Goal.Amount ? "Goal met" : $"{Goal.Amount - n:0.###} {Goal.Nutrient.Unit} to goal";
}

public sealed record GoalWeek(PersonalGoal Goal, int Met, int Complete, int Logged, int Days)
{
    public double Fraction => Complete == 0 ? 0 : (double)Met / Complete;
    public string Summary => Complete == 0 ? "No complete days" : $"{Met} of {Complete} complete days · {Fraction * 100:0.#}%";
    public string Coverage => $"{Logged - Complete} incomplete · {Days - Logged} without food";
}

public sealed record GoalPeriod(NutritionDate[] Days, int Index, int Count)
{
    public NutritionDate Latest => Days[^1];
    public string Heading => Days.Length == 1 ? Latest.Date.ToString("ddd, MMM d, yyyy") :
        $"{Days[0].Date:MMM d} – {Latest.Date:MMM d, yyyy}";

    // Index zero is the end of the selected range. A short first week never borrows outside it.
    public static GoalPeriod Select(NutritionDate[] days, int index, bool weekly)
    {
        int size = weekly ? 7 : 1;
        int count = (days.Length + size - 1) / size;
        if (index < 0)
        {
            int last = Array.FindLastIndex(days, d => d.Logged != null);
            index = weekly || last < 0 ? 0 : days.Length - 1 - last;
        }
        index = Math.Clamp(index, 0, count - 1);
        int stop = days.Length - size * index;
        return new(days[Math.Max(stop - size, 0)..stop], index, count);
    }
}

public sealed record FoodIdea(string Name, string Portion, double Amount, DateOnly Day);
public static class GoalReview
{
    public const string Empty = "Set daily goals or limits for the nutrients you want to follow.";
    public const string IdeasNote = "Based on previous portions in your diary. Check the portion, ingredients and your own restrictions before using an idea.";
    public const string WeeklyNote = "Only complete days count. A missing value means incomplete data. Blank days are shown separately.";
    public static DailyGoal[] On(NutritionDate date, PersonalGoal[] goals) => goals.Select(g =>
        new DailyGoal(g, date.Logged == null ? null : date.Nutrients.GetValueOrDefault(g.Nutrient.Name), date.Logged != null)).ToArray();

    public static GoalWeek[] Week(NutritionDate[] dates, PersonalGoal[] goals)
    {
        int logged = dates.Count(d => d.Logged != null);
        return goals.Select(g =>
        {
            var amounts = dates.Where(d => d.Logged != null).Select(d => d.Nutrients.GetValueOrDefault(g.Nutrient.Name))
                .OfType<double>().ToArray();
            return new GoalWeek(g, amounts.Count(g.Met), amounts.Length, logged, dates.Length);
        }).ToArray();
    }

    public static FoodIdea[] Ideas(IEnumerable<NutritionDate> history, DateOnly date, DailyGoal daily)
    {
        if (daily.Success != false || daily.Goal.Maximum) return [];
        var field = daily.Goal.Field;
        double gap = daily.Goal.Amount - daily.Amount!.Value;
        return history.Where(d => d.Date < date)
            .SelectMany(d => d.Portions.Where(p => p.Amounts[field] is > 0)
                .Select(p => new FoodIdea(p.Name, p.Portion, p.Amounts[field]!.Value, d.Date)))
            .OrderBy(f => Math.Abs(f.Amount - gap)).ThenByDescending(f => f.Day)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
    }

    public static ComparisonTable[] Printable(NutritionComparison report, PersonalGoal[] goals)
    {
        var coverage = NutrientInsights.CoverageFor(report.Days);
        var tables = new List<ComparisonTable>
        {
            new("Data quality", "Only days with food count. Missing portions reduce coverage for that nutrient only.",
                ["Nutrient", "Complete", "Food days", "Coverage", "Missing"], [151, 87, 92, 99, 99],
                coverage.Select(r => new[] { r.Field.Name, $"{r.Complete}", $"{r.Logged}",
                    r.Percent is double n ? $"{n:0.#}%" : "—", $"{r.MissingEntries}" }).ToArray())
        };
        if (goals.Length > 0)
        {
            var stats = Week(report.Days, goals);
            tables.Add(new("Personal nutrient targets", "Current targets applied to the selected period. Counts exclude incomplete and unlogged days.",
                ["Nutrient", "Target", "Met", "Complete", "Missing days"], [139, 150, 60, 82, 97],
                stats.Select(r => new[] { r.Goal.Nutrient.Name, r.Goal.Label, $"{r.Met}", $"{r.Complete}", $"{r.Logged-r.Complete}" }).ToArray()));
            var last = report.Days.LastOrDefault(d => d.Logged != null);
            if (last != null)
                tables.Add(new("Daily goals", $"Latest logged day in this period · {last.Date:MMM d, yyyy}. A dash indicates an incomplete total.",
                    ["Nutrient", "Logged", "Target", "Status"], [127, 113, 130, 158],
                    On(last, goals).Select(r => new[] { r.Goal.Nutrient.Name, r.Value, r.Goal.Label, r.Status }).ToArray()));
        }
        return tables.ToArray();
    }
}
