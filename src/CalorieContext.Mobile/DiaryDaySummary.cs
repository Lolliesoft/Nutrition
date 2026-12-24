using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum EnergyState { Unknown, Normal, Near, Over }

internal static class DiaryMetricLayout
{
    // Keep the three columns on ordinary phones. At larger font scales,
    // allocate a whole row before the amount, unit and target start wrapping.
    internal static bool Stack(double width, double fontScale, int count = 3, bool meal = false) =>
        width > 0 && count > 1 && width < count * (meal ? 74 : 86) * Math.Max(1, fontScale) + (count - 1) * 8;

    internal static bool StackWater(double width, double fontScale) =>
        width > 0 && (width < 256 || width < 225 * Math.Max(1, fontScale));
}

internal readonly record struct ArcLayout(float Radius, float Stroke, float Baseline)
{
    // Allow for the outer stroke at the crown AND the round end caps at the baseline.
    internal static ArcLayout Fit(float width, float height)
    {
        const float inset = 2;
        float stroke = Math.Clamp(Math.Min(width, 2 * height) * .078f, 8, 16);
        float radius = Math.Min((width - stroke) / 2 - inset, height - stroke - inset * 2);
        return new(radius, stroke, height - stroke / 2 - inset);
    }
}

internal readonly record struct DashboardEnergy(double Fraction, double? Balance, EnergyState State)
{
    internal static DashboardEnergy From(DiaryProgress? calories)
    {
        if (calories is not { Fraction: double fraction } known || PlanMetric.Balance(known) is not double balance)
            return default;
        return new(Math.Clamp(fraction, 0, 1), balance, balance < 0 ? EnergyState.Over :
            fraction >= .8 ? EnergyState.Near : EnergyState.Normal);
    }
}

internal readonly record struct DiaryProgress(LoggedNutrient Logged, double? Target)
{
    internal double? Fraction => ComparableTotal is double total ? Math.Min(total / Target!.Value, 1) : null;

    internal double? Remaining => ComparableTotal is double total
        ? HealthAdvisor.TargetRemaining(Target!.Value, total) : null;

    internal bool HasTarget => Target is double target && double.IsFinite(target) && target > 0;

    // Fraction is capped at 100%. Compare the underlying amounts with the same
    // rounding tolerance as the calorie arc and the projected balance text.
    internal bool OverTarget => PlanMetric.Balance(this) is < 0;

    internal static DiaryProgress From(NutrientBalance balance) =>
        new(new(balance.Known, balance.Reported, balance.Count), balance.Target?.Amount);

    private double? ComparableTotal => Logged.IsComplete && HasTarget ? Logged.Subtotal : null;
}

internal sealed record DiaryDaySummary(IReadOnlyList<DiaryMeal> Meals, DiaryProgress Calories, DiaryProgress Protein,
    DiaryProgress Carbs, DiaryProgress Fat, IReadOnlyList<DiaryNutrientTotal> ExtraNutrients)
{
    internal DiaryDaySummary WithGoals(PersonalGoal[] goals) => WithTargets(DailyNutrientTarget.Combine(goals, []));

    internal DiaryDaySummary WithTargets(DailyNutrientTarget[] goals)
    {
        var totals = ExtraNutrients.Select(t =>
        {
            var field = NutritionField.Additional.Single(f => f.Name == t.Nutrient.Name);
            var goal = goals.FirstOrDefault(g => g.Target.Field == field.Index);
            var n = t.Logged;
            return t with { DailyTarget = goal, Balance = new NutrientBalance(field, goal?.Target, n.KnownTotal, n.KnownEntries, n.EntryCount) };
        }).ToArray();
        foreach (var meal in Meals) meal.SetContributions(totals);
        return this with { ExtraNutrients = totals };
    }

    internal static DiaryDaySummary Create(IReadOnlyList<DiaryEntry> entries, DiaryTargets targets,
        IReadOnlyList<DiaryNutrient>? extras = null, IReadOnlyList<DiaryEntry>? drafts = null)
    {
        extras ??= [];
        var byMeal = entries.ToLookup(entry => entry.Meal, StringComparer.Ordinal);
        var plans = (drafts ?? []).ToLookup(entry => entry.Meal, StringComparer.Ordinal);
        var names = DiaryEntry.Meals.Where(meal => meal is "Breakfast" or "Lunch" or "Dinner" or "Snacks" || byMeal.Contains(meal) || plans.Contains(meal))
            .Concat(byMeal.Concat(plans).Select(group => group.Key).Except(DiaryEntry.Meals, StringComparer.Ordinal));
        var meals = names.Select(name => new DiaryMeal(name, byMeal[name], extras) { Draft = plans[name].ToArray() }).ToArray();
        return Totals(entries, targets, extras, meals);
    }

    // A projected Dashboard needs the totals, but never a second set of meal groups and nutrient rows.
    internal static DiaryDaySummary Totals(IReadOnlyList<DiaryEntry> entries, DiaryTargets targets,
        IReadOnlyList<DiaryNutrient> extras, IReadOnlyList<DiaryMeal>? meals = null) =>
        new(meals ?? [],
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Calories), targets.Calories),
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Protein), targets.Protein),
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Carbs), targets.Carbs),
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Fat), targets.Fat),
            DiaryNutrientTotal.ForFoods(entries, extras));
}

internal sealed class DiaryMeal : List<DiaryEntry>
{
    internal DiaryMeal(string name, IEnumerable<DiaryEntry> entries, IReadOnlyList<DiaryNutrient> extras) : base(entries)
    {
        Name = name;
        if (Count == 0)
            return;

        var calories = LoggedNutrient.ForDay(this, static nutrition => nutrition.Calories);
        Energy = calories.Subtotal is not double amount ? "Calories unavailable"
            : calories.IsComplete ? Nutrition.FormatCalories(amount)
            : $"{Nutrition.FormatCalories(amount)} known";
        Macros = DiaryNutrientTotal.ForFoods(this, DiaryNutrient.Macros);
        ExtraNutrients = DiaryNutrientTotal.ForFoods(this, extras);
    }

    public string Name { get; }
    internal IReadOnlyList<DiaryEntry> Draft { get; init; } = [];
    internal static string PlanEnergy(IReadOnlyList<DiaryEntry> foods)
    {
        var calories = LoggedNutrient.ForDay(foods, static n => n.Calories);
        return calories.Subtotal is double total ? Nutrition.FormatCalories(total) + (calories.IsComplete ? "" : " known") : "—";
    }
    public string AddDescription => $"Add food to {Name}";
    public string SaveDescription => $"Save {Name} as a meal";
    public string? Energy { get; }
    public IReadOnlyList<DiaryNutrientTotal> Macros { get; } = [];
    public IReadOnlyList<DiaryNutrientTotal> ExtraNutrients { get; private set; } = [];

    // Row reuse must also respect changes outside this meal (e.g. the selected
    // nutrients or the daily totals used to calculate its contributions).
    internal bool HasSameRows(DiaryMeal other) =>
        Name == other.Name && Energy == other.Energy && this.SequenceEqual(other) &&
        Draft.SequenceEqual(other.Draft) && ExtraNutrients.SequenceEqual(other.ExtraNutrients);

    internal void SetContributions(DiaryNutrientTotal[] day)
    {
        ExtraNutrients = ExtraNutrients.Select((t, index) => t with { Balance = day[index].Balance }).ToArray();
    }
    public bool HasEntries => Count > 0;
}
