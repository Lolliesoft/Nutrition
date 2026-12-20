namespace CalorieContext.Core;

// These comparisons are computed from the active settings. They aren't new goals to sync.
[Flags]
public enum ReviewSource { Personal = 1, Advisor = 2 }

public sealed record ReviewRule(PersonalGoal Target, ReviewSource Source, bool PerMeal)
{
    public NutritionField Field => Target.Nutrient;
    public string Title => Field.Name + (PerMeal ? " per meal" : "");
    public string Origin => Source switch
    {
        ReviewSource.Advisor => "Health Advisor",
        ReviewSource.Personal => "Personal",
        _ => "Personal + Advisor"
    };
    public string Reference => $"{Origin} · {Target.Label}";
    public string? Difference { get; init; }

    public static PersonalGoal[] FromProfile(HealthProfile profile)
    {
        var rules = new List<PersonalGoal>();
        foreach (var field in NutritionField.Food)
            if (NutrientInsights.AdvisorLimit(profile, field.Name) is > 0 and double max && double.IsFinite(max))
                rules.Add(new(field.Index, max, true));
        if (profile.Stones && profile.CalciumTarget is > 0 and double calcium && double.IsFinite(calcium))
            rules.Add(new(NutritionField.Food.Single(f => f.Name == "Calcium").Index, calcium, false));
        return rules.ToArray();
    }

    internal static ReviewRule[] Combine(IEnumerable<PersonalGoal> personal, IEnumerable<PersonalGoal> advisor, double? mealCarbs)
    {
        var daily = personal.Select(t => new ReviewRule(t, ReviewSource.Personal, false))
            .Concat(advisor.Select(t => new ReviewRule(t, ReviewSource.Advisor, false)))
            .Where(r => r.Target.Amount > 0 && double.IsFinite(r.Target.Amount))
            .GroupBy(r => r.Target)
            .Select(g => new ReviewRule(g.Key, g.Aggregate((ReviewSource)0, (s, r) => s | r.Source), false)).ToArray();
        var result = new List<ReviewRule>();
        foreach (var rule in daily)
        {
            var other = daily.FirstOrDefault(r => r.Target.Field == rule.Target.Field && r.Target != rule.Target);
            string? note = null;
            if (other != null)
            {
                bool conflict = rule.Target.Maximum == other.Target.Maximum ||
                    (rule.Target.Maximum ? rule.Target.Amount < other.Target.Amount : other.Target.Amount < rule.Target.Amount);
                if (conflict) note = $"Check settings. {other.Reference}. " + (rule.Target.Maximum == other.Target.Maximum
                    ? "The two values differ." : "The goal exceeds the limit.");
            }
            result.Add(rule with { Difference = note });
        }
        if (mealCarbs is > 0 and double grams && double.IsFinite(grams))
            result.Add(new(new(2, grams, true), ReviewSource.Advisor, true));
        return result.ToArray();
    }
}

public sealed record ReviewPortion(RecordedPortion Food, bool Planned)
{
    public double? Value(ReviewRule rule) => Food.Amounts[rule.Target.Field] is double n && double.IsFinite(n) && n >= 0 ? n : null;
    public string Caption => $"{(Planned ? "Planned" : "Logged")} · {Food.Meal} · {Food.Portion}";
}

public sealed record ReviewReading(DateOnly Day, string? Meal, NutrientBalance Balance, ReviewPortion[] Foods)
{
    internal static IEnumerable<ReviewReading> Measure(ReviewRule rule, DateOnly day, ReviewPortion[] foods)
    {
        if (foods.Length == 0) yield break;
        if (rule.PerMeal)
        {
            foreach (var meal in foods.GroupBy(p => p.Food.Meal, StringComparer.OrdinalIgnoreCase))
                yield return Read(meal.Key, meal.ToArray());
        }
        else yield return Read(null, foods);

        ReviewReading Read(string? meal, ReviewPortion[] portions) => new(day, meal,
            NutrientBalance.From(rule.Field, rule.Target, portions.Select(p => p.Value(rule))), portions);
    }

    public string Title => $"{Day:ddd, MMM d}" + (Meal == null ? "" : $" · {Meal}");
    public bool Over => Balance.Target is { Maximum: true } t && Balance.Known > t.Amount;
    public string Outcome => Balance.ProgressText + (!Balance.Complete && Over ? " · Already over limit" : "");
    public int Priority => Over ? 0 : !Balance.Complete ? 1 : Balance.Met == false ? 2 : 3;
}

public sealed class ReviewResult
{
    public ReviewRule Rule { get; }
    public ReviewReading[] Readings { get; }
    public int Complete { get; }
    public int Met { get; }
    public int Incomplete => Readings.Length - Complete;
    public int LoggedDays { get; }
    public int Over { get; }
    public double? Average { get; }
    public double? PreviousAverage { get; }
    public int PreviousComplete { get; }
    public string Summary { get; }
    public string? Comparison { get; }
    public string? Pattern { get; }
    public string? Missing { get; }
    public int Priority => Readings.Length == 0 ? 4 : Readings.Min(r => r.Priority);

    internal ReviewResult(ReviewRule rule, ReviewReading[] current, ReviewReading[] previous, int days)
    {
        Rule = rule;
        Readings = current;
        LoggedDays = current.Select(r => r.Day).Distinct().Count();
        var known = current.Where(r => r.Balance.Complete).ToArray();
        Complete = known.Length;
        Met = known.Count(r => r.Balance.Met == true);
        Over = current.Count(r => r.Over);
        var prior = previous.Where(r => r.Balance.Complete).ToArray();
        PreviousComplete = prior.Length;
        Average = known.Select(r => r.Balance.Total).Average();
        PreviousAverage = prior.Select(r => r.Balance.Total).Average();
        string unit = rule.Field.Unit;
        string group = rule.PerMeal ? "meals" : "days";
        string verdict = rule.Target.Maximum ? "within limit" : "at goal";
        if (current.Length == 0) Summary = "No food logged";
        else if (days == 1 && !rule.PerMeal) Summary = current[0].Outcome;
        else
        {
            Summary = Complete == 0 ? $"No complete {group}" : $"{Met}/{Complete} complete {group} {verdict}";
            if (Incomplete > 0) Summary += $" · {Incomplete} incomplete";
            if (Over > 0 && days == 1) Summary += $" · {Over} over limit";
            if (days > 1 && Average.HasValue) Summary += $"\nAverage {Average:0.###} {unit}" + (rule.PerMeal ? " per meal" : " per day");
        }
        if (days > 1 && Complete >= 2 && PreviousComplete >= 2)
        {
            var delta = Math.Round(Average!.Value - PreviousAverage!.Value, 3);
            Comparison = $"Previous {days} days · {PreviousAverage:0.###} {unit} across {PreviousComplete} complete {group}. " +
                (delta == 0 ? "Same average." : $"Change {delta:+0.###;-0.###} {unit}.");
        }

        // Never use incomplete totals to rank contributors or describe a gap.
        var outside = known.Where(r => r.Balance.Met == false).ToArray();
        var focus = outside.Length > 0 ? outside : known;
        var items = focus.SelectMany(r => r.Foods.Select(p => (r.Day, p.Food.Meal, p.Food.Name, Value: p.Value(rule)!.Value)))
            .Where(x => x.Value > 0).ToArray();
        if (items.Length > 0)
        {
            var meal = items.GroupBy(i => i.Meal).OrderByDescending(g => g.Sum(i => i.Value)).First();
            var food = items.GroupBy(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Sum(i => i.Value)).First();
            string scope = outside.Length == 0 ? $"Complete {group}" :
                rule.Target.Maximum ? $"Above limit ({outside.Length})" : $"Below goal ({outside.Length})";
            Pattern = (days > 1 || rule.PerMeal ? scope + " · " : "") +
                $"Largest share from {meal.Key} ({meal.Sum(i => i.Value) / items.Sum(i => i.Value):0.#%}). " +
                $"Top food by amount: {food.Key} · {food.Sum(i => i.Value):0.###} {unit}" +
                (days == 1 ? "." : $" on {food.Select(i => i.Day).Distinct().Count()} of {focus.Select(i => i.Day).Distinct().Count()} dates.");
        }
        var gaps = current.SelectMany(r => r.Foods).Where(f => !f.Value(rule).HasValue)
            .GroupBy(f => f.Food.Name.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (gaps != null) Missing = $"Missing {rule.Field.Name.ToLowerInvariant()} · {gaps.Key}" + (gaps.Count() == 1 ? "" : $" × {gaps.Count()}");
    }
}

// A bounded snapshot for the selected date, two consecutive 30-day windows and one draft.
public sealed class AdvisorReview
{
    private readonly Dictionary<DateOnly, ReviewPortion[]> logged;
    private readonly ReviewPortion[] planned;
    public DateOnly End { get; }
    public ReviewRule[] Rules { get; }
    public int PlannedCount => planned.Length;

    public AdvisorReview(DateOnly end, IEnumerable<PersonalGoal> goals, IEnumerable<PersonalGoal> advisor,
        double? mealCarbs, Dictionary<DateOnly, RecordedPortion[]> history, RecordedPortion[] plan)
    {
        End = end;
        Rules = ReviewRule.Combine(goals, advisor, mealCarbs);
        logged = history.Where(d => d.Key <= end && end.DayNumber - d.Key.DayNumber < 60 && d.Value.Length > 0)
            .ToDictionary(d => d.Key, d => d.Value.Select(f => new ReviewPortion(f, false)).ToArray());
        planned = plan.Select(f => new ReviewPortion(f, true)).ToArray();
    }

    public DateOnly Start(int days) => End.AddDays(-Math.Min(days - 1, End.DayNumber));
    public string Period(int days) => days == 1 ? $"{End:dddd, MMM d, yyyy}" : $"{Start(days):MMM d, yyyy} – {End:MMM d, yyyy}";
    public int LoggedDays(int days) => logged.Keys.Count(day => day >= Start(days));
    public string Scope(int days, bool projected) => days > 1
        ? $"{LoggedDays(days)} days logged. Averages use complete totals only. Plans excluded."
        : projected ? $"Consumed plus {planned.Length} planned portion{(planned.Length == 1 ? "" : "s")}." : "Logged portions only.";

    public ReviewResult[] Results(int days, bool projected)
    {
        if (days is not (1 or 7 or 30)) throw new ArgumentOutOfRangeException(nameof(days));
        return Rules.Select(rule =>
        {
            var current = new List<ReviewReading>();
            var previous = new List<ReviewReading>();
            for (int i = 0; i < (days == 1 ? 1 : 2 * days) && i <= End.DayNumber; i++)
            {
                var day = End.AddDays(-i);
                var foods = logged.GetValueOrDefault(day) ?? [];
                if (days == 1 && projected) foods = [.. foods, .. planned];
                (i < days ? current : previous).AddRange(ReviewReading.Measure(rule, day, foods));
            }
            return new ReviewResult(rule, current.ToArray(), previous.ToArray(), days);
        }).OrderByDescending(r => r.Rule.Difference != null).ThenBy(r => r.Priority).ThenBy(r => r.Rule.Target.Field).ToArray();
    }
}
