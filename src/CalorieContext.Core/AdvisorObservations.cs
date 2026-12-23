namespace CalorieContext.Core;

// A diary habit can be shown before the user sets numeric checks. Never infer a
// skipped meal from the absence of an entry, or count two portions as two dates.
public sealed record MealRoutine(string Meal, int Days, DateOnly Latest, string? Food, int FoodDays)
{
    internal static MealRoutine? Find(KeyValuePair<DateOnly, ReviewPortion[]>[] logged)
    {
        if (logged.Length < 2) return null;
        var meal = logged.SelectMany(day => day.Value.Select(p =>
                (Day: day.Key, Meal: p.Food.Meal.Trim(), Food: p.Food.Name.Trim())))
            .Where(p => p.Meal.Length > 0)
            .GroupBy(p => p.Meal, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Name = g.Key, Rows = g, Days = g.Select(p => p.Day).Distinct().Count() })
            .Where(g => g.Days >= 2)
            .OrderByDescending(g => g.Days).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        if (meal == null) return null;
        var food = meal.Rows.Where(p => p.Food.Length > 0)
            .GroupBy(p => p.Food, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Name = g.Key, Days = g.Select(p => p.Day).Distinct().Count(), Latest = g.Max(p => p.Day) })
            .Where(g => g.Days >= 2)
            .OrderByDescending(g => g.Days).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        return new(meal.Name, meal.Days, food?.Latest ?? meal.Rows.Max(p => p.Day), food?.Name, food?.Days ?? 0);
    }
}

// Each observation points to a date that actually contributed to it. The summary
// export stays aggregate-only and deliberately excludes observations and examples.
public sealed record AdvisorObservation(CheckPattern Pattern, string Detail, CheckDate Example)
{
    public static AdvisorObservation[] Highlights(AdvisorInsights report) =>
        report.Patterns.Where(p => p.Rule.Difference == null && p.Current.Complete >= 2)
            .DistinctBy(p => (p.Rule.Target.Field, p.Rule.PerMeal))
            .Take(3).Select(Describe).ToArray();

    private static AdvisorObservation Describe(CheckPattern pattern)
    {
        var days = pattern.Dates.Where(d => d.Complete).ToArray();
        var rule = pattern.Rule;
        var sample = days[0].Readings[0].Balance;
        var byMeal = days.SelectMany(day => day.Readings.SelectMany(r => r.Foods)
                .GroupBy(p => p.Food.Meal, StringComparer.OrdinalIgnoreCase)
                .Select(meal => (Day: day, Meal: meal.Key, Amount: meal.Sum(p => p.Value(rule)!.Value))))
            .GroupBy(x => x.Meal, StringComparer.OrdinalIgnoreCase);

        if (rule.PerMeal)
        {
            // Only the named meal may count against its own limit, even when a
            // different meal exceeded the same limit on the same date.
            var repeat = byMeal.Select(g => new { Meal = g.Key, Dates = g.Count(),
                    Over = g.Where(x => x.Amount > rule.Target.Amount).ToArray() })
                .Where(g => g.Over.Length >= 2)
                .OrderByDescending(g => g.Over.Length).ThenBy(g => g.Meal, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (repeat != null)
                return new(pattern, $"{repeat.Meal} exceeded your limit on {repeat.Over.Length} of {repeat.Dates} dates with that meal logged. " +
                    $"It averaged {sample.Amount(repeat.Over.Average(x => x.Amount))} on the dates it went over.", repeat.Over[^1].Day);
        }
        else
        {
            // Compare the same meal on different days. An unlogged meal isn't a
            // measured zero. Prefer the best supported comparison in both groups.
            var contrast = byMeal.Select(g => new { Meal = g.Key, Outside = g.Where(x => x.Day.Outside).ToArray(),
                    Within = g.Where(x => !x.Day.Outside).ToArray() })
                .Where(g => g.Outside.Length >= 2 && g.Within.Length >= 2)
                .OrderByDescending(g => Math.Min(g.Outside.Length, g.Within.Length))
                .ThenByDescending(g => g.Outside.Length + g.Within.Length)
                .ThenBy(g => g.Meal, StringComparer.OrdinalIgnoreCase);
            foreach (var meal in contrast)
            {
                var outside = sample.Amount(meal.Outside.Average(x => x.Amount));
                var within = sample.Amount(meal.Within.Average(x => x.Amount));
                if (outside == within) continue;
                string missed = rule.Target.Maximum ? "above your daily limit" : "below your daily goal";
                string met = rule.Target.Maximum ? "within it" : "at or above it";
                return new(pattern, $"{meal.Meal} averaged {outside} on {meal.Outside.Length} days {missed} " +
                    $"and {within} on {meal.Within.Length} days {met}.", meal.Outside[^1].Day);
            }
        }

        // Only adjacent calendar dates can form a run. Missing values and
        // unlogged dates interrupt it, including at the end of a period.
        var run = pattern.Dates.Reverse().TakeWhile(d => d.Complete && !d.Outside).ToArray();
        if (run.Length >= 2)
        {
            string outcome = rule.PerMeal ? "Every logged meal was within your limit" :
                rule.Target.Maximum ? "Your total stayed within your limit" : "Your total reached your goal";
            return new(pattern, $"{outcome} for {run.Length} consecutive days, {run[^1].Day:MMM d} – {run[0].Day:MMM d}.", run[0]);
        }

        string unit = rule.PerMeal ? "meal" : "daily";
        var totals = days.SelectMany(d => d.Readings).Select(r => r.Balance.Known).ToArray();
        return new(pattern, $"Your average {unit} total was {sample.Amount(totals.Average())} across {days.Length} complete days.", days[^1]);
    }
}
