namespace CalorieContext.Core;

// Amounts are the values for the logged portion, including real zeroes.
public sealed record RecordedPortion(long Id, string Meal, string Name, double?[] Amounts, int Corrections, string Portion = "Logged portion");
public sealed record NutrientReading(DateOnly Day, double Amount);
public sealed record FoodContribution(string Name, double Amount, int Count, double Share);
public sealed record MissingSource(string Name, int Entries, int Days);
public sealed record CoverageRow(NutritionField Field, int Complete, int Logged, int MissingEntries)
{
    public double? Percent => Logged == 0 ? null : 100d * Complete / Logged;
    public string Description => Percent.HasValue ? $"{Complete} of {Logged} days complete · {Percent:0.#}%" : "No food days";
}

public sealed record NutrientInsights(NutritionField Field, CoverageRow Coverage, NutrientReading[] Readings,
    FoodContribution[] Contributors, MissingSource[] FrequentGaps, int KnownPortions, int TotalPortions, double KnownTotal)
{
    public static CoverageRow[] CoverageFor(NutritionDate[] dates)
    {
        var logged = dates.Where(d => d.Logged != null).ToArray();
        return NutritionField.Food.Select(field => new CoverageRow(field,
            logged.Count(d => Total(d, field).HasValue), logged.Length,
            logged.Sum(d => d.Gaps.Count(g => g.Lacks(field.Name)))))
            .OrderByDescending(r => r.MissingEntries).ThenBy(r => r.Field.Index).ToArray();
    }

    private static double? Total(NutritionDate date, NutritionField field) => field.Index switch
    {
        0 => date.Logged?.Calories, 1 => date.Logged?.Protein,
        2 => date.Logged?.Carbs, 3 => date.Logged?.Fat,
        _ => date.Nutrients.GetValueOrDefault(field.Name)
    };

    public static NutrientInsights For(NutritionDate[] dates, NutritionField field)
    {
        var values = new List<NutrientReading>();
        var amounts = new List<(string Name, double Amount)>();
        var gaps = new List<(string Name, DateOnly Day)>();
        int logged = 0;
        foreach (var day in dates.Where(d => d.Logged != null))
        {
            logged++;
            if (Total(day, field) is double amount) values.Add(new(day.Date, amount));
            foreach (var food in day.Portions)
            {
                if (food.Amounts[field.Index] is double n) amounts.Add((food.Name.Trim(), n));
                else gaps.Add((food.Name.Trim(), day.Date));
            }
        }
        // Contributions include known portions on incomplete days. Only complete days feed the trend.
        var total = amounts.Sum(p => p.Amount);
        var contributions = amounts.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, Sum: g.Sum(x => x.Amount), Count: g.Count()))
            .Where(g => g.Sum > 0 && double.IsFinite(total))
            .OrderByDescending(g => g.Sum).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new FoodContribution(g.Key, g.Sum, g.Count, g.Sum / total)).ToArray();
        var missing = gaps.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new MissingSource(g.Key, g.Count(), g.Select(x => x.Day).Distinct().Count()))
            .OrderByDescending(g => g.Entries).ThenByDescending(g => g.Days)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(field, new(field, values.Count, logged, gaps.Count), values.ToArray(), contributions, missing,
            amounts.Count, amounts.Count + gaps.Count, total);
    }

    public string ContributionNote => TotalPortions == 0 ? "No foods logged in this period." :
        KnownPortions == 0 ? "No recorded values for this nutrient." :
        !double.IsFinite(KnownTotal) ? "The recorded total is too large to display." :
        $"{KnownTotal:N2} {Field.Unit} in {KnownPortions} of {TotalPortions} portions. Shares use known amounts only, including partial days. Foods with the same name are grouped.";

    public string? LimitSummary(double? limit)
    {
        if (limit is not > 0 || !double.IsFinite(limit.Value)) return null;
        var days = Readings.Count(d => d.Amount > limit);
        var summary = Readings.Length == 0 ? "No complete days to compare." :
            $"Above on {days} of {Readings.Length} complete days.";
        return $"Current daily limit · {limit:G} {Field.Unit}\n{summary} Missing days are excluded.";
    }

    public static double? AdvisorLimit(HealthProfile profile, string nutrient) => nutrient switch
    {
        "Sodium" when profile.Stones || profile.Cardiovascular || profile.HighBloodPressure || profile.ChronicKidneyDisease => profile.SodiumBudget,
        "Saturated fat" when profile.Liver || profile.Cardiovascular || profile.Hyperlipidemia => profile.SaturatedFatBudget,
        "Carbs" when profile.Diabetes => profile.CarbohydrateBudget,
        "Potassium" when profile.ChronicKidneyDisease => profile.KidneyPotassiumBudget,
        "Phosphorus" when profile.ChronicKidneyDisease => profile.KidneyPhosphorusBudget,
        "Protein" when profile.ChronicKidneyDisease => profile.KidneyProteinBudget,
        _ => null
    };
}
