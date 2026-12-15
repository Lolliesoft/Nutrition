namespace CalorieContext.Mobile;

internal enum PlanOrigin { Drafts, Logged, Both, Template }

internal readonly record struct PlanSlot(DateOnly Day, string Meal);

internal sealed record ReusablePlan(DateOnly Anchor, bool IsWeek, PlanOrigin Origin, DiaryEntry[] Foods,
    string? TemplateId = null, string? Name = null)
{
    internal const int MaxName = 60;
    internal static bool ValidName(string? name) => name is { Length: > 0 and <= MaxName }
        && name == name.Trim() && !name.Any(char.IsControl);

    internal ReusablePlan SelectMeals(IEnumerable<PlanSlot> selected)
    {
        var slots = selected.ToHashSet();
        return this with { Foods = Foods.Where(food => slots.Contains(new(food.Day, food.Meal))).ToArray() };
    }

    internal bool StillMatches(ReusablePlan? current) => current is not null
        && current.TemplateId == TemplateId && current.Name == Name && current.IsWeek == IsWeek
        && current.SelectMeals(Foods.Select(food => new PlanSlot(food.Day, food.Meal))).Foods.SequenceEqual(Foods);

    // A weekly template retains weekdays even if the device changes its first day of the week.
    internal DiaryEntry[] MapTo(DateOnly destination, MealPlanWeek week)
    {
        if (Foods.Length == 0 || destination < week.First || destination > week.Last)
            throw new InvalidOperationException("Choose a destination and at least one meal.");
        return Foods.Select(food =>
        {
            int offset = ((int)food.Day.DayOfWeek - (int)week.First.DayOfWeek + 7) % 7;
            if (IsWeek && offset > week.Last.DayNumber - week.First.DayNumber)
                throw new InvalidOperationException("Choose a week that contains all the selected weekdays.");
            // Copies carry the portion, never a second claim on the original cooked batch.
            return food with { Id = 0, Day = IsWeek ? week.First.AddDays(offset) : destination, IsProblemFood = false,
                LeftoverId = null };
        }).ToArray();
    }
}

internal sealed record PlanCopyDay(DateOnly Day, DiaryEntry[] Added, DiaryEntry[] Skipped, DiaryDaySummary Projection)
{
    public string Date => Day.ToString("dddd, MMM d, yyyy");
    public string Foods => string.Join("\n", Added.Concat(Skipped).Select(food => food.Meal).Distinct().Select(meal =>
    {
        var lines = Added.Where(f => f.Meal == meal).Select(f => $"+ {Describe(f)}")
            .Concat(Skipped.Where(f => f.Meal == meal).Select(f => $"Already there · {Describe(f)}"));
        return $"{meal}\n{string.Join("\n", lines)}";
    }));
    public PlanImpact[] Totals => PlanMetric.All.Select(metric => metric.Impact(metric.Read(Projection))).ToArray();

    private static string Describe(DiaryEntry entry) => entry.PortionDescription is string amount
        ? $"{entry.Name} · {amount}" : entry.Name;

    internal static PlanCopyDay Create(DateOnly day, IEnumerable<DiaryEntry> incoming,
        IEnumerable<DiaryEntry> existing, DiaryTargets targets)
    {
        var foods = existing.ToList();
        // Count occurrences, rather than using a set. Two identical servings in a
        // source meal and one at the destination should add exactly one serving.
        var occurrences = foods.GroupBy(food => food with { Id = 0, IsProblemFood = false, LeftoverId = null })
            .ToDictionary(group => group.Key, group => group.Count());
        var added = new List<DiaryEntry>();
        var skipped = new List<DiaryEntry>();
        foreach (var food in incoming)
        {
            if (occurrences.TryGetValue(food, out int count) && count > 0)
            {
                skipped.Add(food);
                occurrences[food] = count - 1;
            }
            else
                added.Add(food);
        }
        foods.AddRange(added);
        return new(day, added.ToArray(), skipped.ToArray(), DiaryDaySummary.Create(foods, targets));
    }
}

internal sealed record PlanShoppingUpdate(IReadOnlyList<ShoppingItem> Before, ShoppingItem[] Planned)
{
    internal IReadOnlyList<ShoppingItem> After { get; } = ShoppingList.Refresh(Before, Planned);

    internal IEnumerable<string> Changes()
    {
        var prior = Before.Where(item => !item.IsManual).ToDictionary(item => item.Identity);
        foreach (var item in After.Where(item => !item.IsManual))
        {
            if (!prior.Remove(item.Identity, out var original))
                yield return $"+ {item.Name} · {item.Portion}";
            else if (original.Quantity != item.Quantity)
                yield return $"{item.Name} · {original.Portion} → {item.Portion}";
        }
        foreach (var item in prior.Values)
            yield return item.Adjustment is null ? $"Remove {item.Name} · {item.Portion}"
                : $"Keep as manual · {item.Name} · {item.Portion}";
    }
}

internal sealed record PlanCopyPreview(ReusablePlan Source, DateOnly Destination, MealPlanWeek Week,
    DiaryTargets Targets, IReadOnlyList<DiaryEntry> Logged, IReadOnlyList<DiaryEntry> Draft,
    PlanCopyDay[] Days, PlanShoppingUpdate? Shopping)
{
    internal int Count => Days.Sum(day => day.Added.Length);
    internal int Skipped => Days.Sum(day => day.Skipped.Length);
    internal string Range => Source.IsWeek ? Week.DateRange : Destination.ToString("ddd, MMM d, yyyy");
    internal bool Matches(PlanCopyPreview fresh) =>
        Targets == fresh.Targets && Logged.SequenceEqual(fresh.Logged) && Draft.SequenceEqual(fresh.Draft)
        && Days.SelectMany(day => day.Added).SequenceEqual(fresh.Days.SelectMany(day => day.Added))
        // Refresh can assign new IDs to preserved shopping edits. Compare the inputs.
        && (Shopping is null || fresh.Shopping is { } update && Shopping.Before.SequenceEqual(update.Before)
            && Shopping.Planned.SequenceEqual(update.Planned));
}
