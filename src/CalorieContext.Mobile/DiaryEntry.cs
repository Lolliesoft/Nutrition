namespace CalorieContext.Mobile;

internal readonly record struct Nutrition(double Calories, double? Protein, double? Carbs, double? Fat)
{
    internal Nutrition ForGrams(double grams)
    {
        var factor = grams / 100;
        return new(Calories * factor, Protein * factor, Carbs * factor, Fat * factor);
    }

    internal static Nutrition Total(IReadOnlyList<DiaryEntry> entries) => new(
        entries.Sum(entry => entry.Nutrition.Calories),
        SumKnown(entries.Select(entry => entry.Nutrition.Protein)),
        SumKnown(entries.Select(entry => entry.Nutrition.Carbs)),
        SumKnown(entries.Select(entry => entry.Nutrition.Fat)));

    private static double? SumKnown(IEnumerable<double?> amounts)
    {
        double total = 0;
        foreach (var amount in amounts)
        {
            if (amount is not double known)
                return null;

            total += known;
        }
        return total;
    }

    internal static string FormatGrams(double? amount) => amount is double known ? $"{known:0.#} g" : "—";
}

internal sealed record DiaryEntry(long Id, DateOnly Day, string Meal, string Name, double? Grams,
    int? FoodId, Nutrition Nutrition)
{
    internal static IReadOnlyList<string> Meals { get; } =
        ["Breakfast", "Morning snack", "Lunch", "Afternoon snack", "Dinner", "Evening snack", "Snacks"];

    public string Description => Grams is double grams ? $"{Meal} · {grams:0.##} g" : Meal;
    public string Energy => $"{Nutrition.Calories:0.#} kcal";
}
