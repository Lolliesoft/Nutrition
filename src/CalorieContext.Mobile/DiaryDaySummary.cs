namespace CalorieContext.Mobile;

internal readonly record struct DiaryProgress(LoggedNutrient Logged, double? Target)
{
    internal double? Fraction => ComparableTotal is double total ? Math.Min(total / Target!.Value, 1) : null;

    internal double? Remaining => Target - ComparableTotal;

    internal bool HasTarget => Target is double target && double.IsFinite(target) && target > 0;

    private double? ComparableTotal => Logged.IsComplete && HasTarget ? Logged.Subtotal : null;
}

internal sealed record DiaryDaySummary(IReadOnlyList<DiaryMeal> Meals, DiaryProgress Calories, DiaryProgress Protein,
    DiaryProgress Carbs, DiaryProgress Fat)
{
    internal static DiaryDaySummary Create(IReadOnlyList<DiaryEntry> entries, DiaryTargets targets)
    {
        var byMeal = entries.ToLookup(entry => entry.Meal, StringComparer.Ordinal);
        var names = DiaryEntry.Meals.Where(meal => meal is "Breakfast" or "Lunch" or "Dinner" or "Snacks" || byMeal.Contains(meal))
            .Concat(byMeal.Select(group => group.Key).Except(DiaryEntry.Meals, StringComparer.Ordinal));
        return new DiaryDaySummary(
            names.Select(name => new DiaryMeal(name, byMeal[name])).ToArray(),
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Calories), targets.Calories),
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Protein), targets.Protein),
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Carbs), targets.Carbs),
            new(LoggedNutrient.ForDay(entries, static nutrition => nutrition.Fat), targets.Fat));
    }
}

internal sealed class DiaryMeal : List<DiaryEntry>
{
    internal DiaryMeal(string name, IEnumerable<DiaryEntry> entries) : base(entries)
    {
        Name = name;
        if (Count == 0)
            return;

        var calories = LoggedNutrient.ForDay(this, static nutrition => nutrition.Calories);
        Energy = calories.Subtotal is not double amount ? "Calories unavailable"
            : calories.IsComplete ? Nutrition.FormatCalories(amount)
            : $"{Nutrition.FormatCalories(amount)} known";
    }

    public string Name { get; }
    public string AddDescription => $"Add food to {Name}";
    public string SaveDescription => $"Save {Name} as a meal";
    public string? Energy { get; }
    public bool HasEntries => Count > 0;
}
