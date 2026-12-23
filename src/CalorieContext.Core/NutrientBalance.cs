namespace CalorieContext.Core;

// A count of zero with no food is different from a measured zero in a logged portion.
public readonly record struct NutrientBalance(NutritionField Field, PersonalGoal? Target, double Known,
    int Reported, int Count)
{
    public bool Complete => Count > 0 && Count == Reported && double.IsFinite(Known);
    public double? Total => Complete ? Known : null;
    public double? Fraction => Complete && Target != null ? Math.Clamp(Known / Target.Amount, 0, 1) : null;
    // Use the same tolerance as Health Advisor even when the known subtotal
    // is only part of the day. Decimal portions can sum just above a limit.
    private double Remaining => Target is { } goal ? HealthAdvisor.TargetRemaining(goal.Amount, Known) : double.NaN;
    public bool OverLimit => Target is { Maximum: true } && Remaining < 0;
    public bool? Met => Complete && Target != null ? (Target.Maximum ? !OverLimit : Remaining <= 0) : null;
    public string Amount(double? value) => value is double n && double.IsFinite(n)
        ? $"{n:0.###} {Field.Unit}" : "—";
    public string Reading => Reported == 0 ? "—" : Amount(Known) + (Complete ? "" : " known");
    public string Status => Count == 0 ? "No food" : !Complete ? $"{Reported}/{Count} with data" :
        Target == null ? "" : Target.Maximum
            ? OverLimit ? $"{Amount(-Remaining)} over limit"
                : Remaining == 0 ? "At limit" : $"{Amount(Remaining)} left"
            : Remaining <= 0 ? "Goal met" : $"{Amount(Remaining)} to goal";
    public string ProgressText => $"{Reading}" + (Status.Length == 0 ? "" : $" · {Status}");

    public NutrientBalance Add(double? amount) => amount is double value && value >= 0 && double.IsFinite(value)
        ? this with { Known = Known + value, Reported = Reported + 1, Count = Count + 1 }
        : this with { Count = Count + 1 };

    public static NutrientBalance From(NutritionField field, PersonalGoal? target, IEnumerable<double?> amounts)
    {
        var result = new NutrientBalance(field, target, 0, 0, 0);
        foreach (var amount in amounts) result = result.Add(amount);
        return result;
    }

    public string? ShareOf(NutrientBalance day) => Field == day.Field && Complete && day.Total is > 0
        ? $"{Known / day.Known:0.#%} of day" : null;

    public double? Gap => Target != null && (Complete || Count == 0)
        ? Math.Max(0, Target.Maximum ? -Remaining : Remaining) : null;
}

public readonly record struct PortionImpact(NutrientBalance Before, double? Value)
{
    public NutrientBalance After => Before.Add(Value);
    public string Change => $"{Before.Field.Name} · {Before.Amount(Value)}";
    public string Result => After.Complete ? After.ProgressText : "Incomplete · " + After.ProgressText;

    // Compare two possible portions of the same meal, without treating an unknown as favourable.
    public double? ImprovementOver(double? original) => Before.Add(original).Gap - After.Gap;
}

public static class ServingOptions
{
    // Explore quarter servings for one selected goal. Only use known limits, and never
    // claim a portion fits if a configured upper limit cannot be evaluated.
    public static double? Closest(IReadOnlyList<PortionImpact> perServing, int field)
    {
        var focus = perServing.FirstOrDefault(x => x.Before.Field.Index == field);
        if (focus.Before.Target is not { Maximum: false } || focus.Before.Gap is not > 0 || focus.Value is not > 0)
            return null;
        double best = focus.Before.Gap.Value;
        double? servings = null;
        for (int i = 1; i <= 16; i++)
        {
            double count = i / 4d;
            double distance = Math.Abs(focus.Value.Value * count - focus.Before.Gap.Value);
            if (distance >= best) continue;
            if (perServing.Any(x => x.Before.Target?.Maximum == true &&
                x.Before.Add(x.Value * count).Met != true)) continue;
            servings = count;
            best = distance;
        }
        return servings;
    }
}
