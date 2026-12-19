namespace CalorieContext.Mobile;

internal enum ComparisonFood { Calories, Protein, Carbs, Fat }

internal sealed record HealthNutritionDay(DateOnly Date, string Reading, string Food, double HealthFraction, double FoodFraction)
{
    public string Label => Date.ToString("ddd d");
}

internal sealed record HealthFoodComparison(string Summary, string Groups, HealthNutritionDay[] Days)
{
    internal static HealthFoodComparison Compare(ConnectedSeries series, IEnumerable<TrendDay> diet, ComparisonFood food,
        ActivityGoalHistory goals, bool previousFoodDay = false)
    {
        var lookup = diet.ToDictionary(d => d.Date);
        var pairs = new List<(DateOnly Date, double Health, double Food, double? Goal)>();
        foreach (var date in series.Days)
        {
            if (previousFoodDay && date.Date == DateOnly.MinValue) continue;
            var foodDay = previousFoodDay ? date.Date.AddDays(-1) : date.Date;
            if (date.Reading is not { State: HealthReadState.Available, Value.Number: var health } ||
                !lookup.TryGetValue(foodDay, out var day)) continue;
            var nutrition = food switch
            {
                ComparisonFood.Calories => day.Calories,
                ComparisonFood.Protein => day.Protein,
                ComparisonFood.Carbs => day.Carbs,
                ComparisonFood.Fat => day.Fat,
                _ => throw new ArgumentOutOfRangeException(nameof(food))
            };
            if (nutrition is { EntryCount: > 0, IsComplete: true, Subtotal: double amount })
                pairs.Add((foodDay, health, amount, goals.Goal(date.Date, series.Metric)));
        }
        if (pairs.Count == 0) return new("No matching days in this period.", "", []);
        string Health(double n) => ActivityGoals.Format(series.Metric, n);
        string Food(double n) => food == ComparisonFood.Calories ? $"{n:N0} kcal" : $"{n:0.#} g";
        string summary = pairs.Count == 1 ? "1 matching day" : $"{pairs.Count} matching days";
        summary += $" · Average {Health(pairs.Average(p => p.Health))} and {Food(pairs.Average(p => p.Food))}";
        double maxHealth = pairs.Max(p => p.Health);
        double maxFood = pairs.Max(p => p.Food);
        var groups = "";
        var met = pairs.Where(p => p.Health >= p.Goal).Select(p => p.Food).ToArray();
        var below = pairs.Where(p => p.Health < p.Goal).Select(p => p.Food).ToArray();
        if (met.Length > 0 && below.Length > 0)
            groups = $"Average {food.ToString().ToLowerInvariant()} when goal met ({met.Length}d) {Food(met.Average())} · Below goal ({below.Length}d) {Food(below.Average())}";
        return new(summary, groups, pairs.Select(p => new HealthNutritionDay(p.Date, Health(p.Health), Food(p.Food),
            maxHealth > 0 ? p.Health / maxHealth : 0, maxFood > 0 ? p.Food / maxFood : 0)).ToArray());
    }
}
