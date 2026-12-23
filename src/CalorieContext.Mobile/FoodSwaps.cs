using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record SwapGoal(string Title, DiaryNutrient? Field = null, bool Higher = false)
{
    internal bool FillGap { get; init; }
    internal GoalBaseline? Personal { get; init; }
    internal GoalBaseline[] Limits { get; init; } = [];

    internal static SwapGoal[] PersonalChoices(SwapContext context)
    {
        var advisor = GoalBaseline.AdvisorLimits(context.Advisor);
        var targets = DailyNutrientTarget.Combine(context.Goals, advisor);
        var fields = GoalBaseline.For(targets.Select(t => t.Target), context.Rest);
        var limits = GoalBaseline.For(context.Goals.Where(g => g.Maximum).Union(advisor), context.Rest);
        return fields.Select((b, i) =>
        {
            var target = b.Balance.Target!;
            return new SwapGoal($"{b.Nutrient.Name} · {target.Label} · {targets[i].Origin}",
                b.Nutrient, !target.Maximum) { Personal = b, Limits = limits };
        }).ToArray();
    }

    internal bool Improves(Nutrition before, Nutrition after) =>
        Improvement(before, after) is double gain && (Personal != null ? gain > 1e-9 : gain >= 0.005);

    private double? PersonalImprovement(Nutrition before, Nutrition after)
    {
        // Reject missing limits and any new or increased excess. Recheck after editing a serving.
        foreach (var limit in Limits)
        {
            var next = limit.Including(after).After;
            var previous = limit.Including(before).After;
            if (!next.Complete || next.Met != true && (previous.Gap == null || next.Gap > previous.Gap)) return null;
        }
        return Personal!.Including(after).ImprovementOver(Read(before));
    }
    internal static SwapGoal ForGap(DiaryNutrient field) => new($"Reports {field.Name.ToLowerInvariant()}", field) { FillGap = true };
    internal static readonly DiaryNutrient Calories = new(0, "Calories", "kcal", n => n.Calories);
    internal static readonly SwapGoal[] All =
    [
        new("Fewer calories", Calories),
        new("Lower sodium", DiaryNutrient.Optional[0]),
        new("Lower saturated fat", DiaryNutrient.Optional[1]),
        new("Higher protein", DiaryNutrient.Macros[0], true),
        new("Higher fibre", DiaryNutrient.Optional.Single(n => n.Name == "Fibre"), true),
        new("Lower carbs", DiaryNutrient.Macros[1]),
        new("Compare portions")
    ];

    internal double? Read(Nutrition nutrition) => Field?.Read(nutrition) is double n && n >= 0 && double.IsFinite(n) ? n : null;

    internal double? Improvement(Nutrition before, Nutrition after) =>
        Personal != null ? PersonalImprovement(before, after) :
        FillGap ? Read(before) == null && Read(after) != null ? NutritionQuality.Count(after) : null :
        Field == null ? 0 : (Read(after) - Read(before)) * (Higher ? 1 : -1);

    internal string Difference(Nutrition before, Nutrition after)
    {
        if (Personal != null) return $"{Personal.Nutrient.Name} after swap · {Personal.Including(after).Result}";
        if (Field == null) return Nutrition.FormatCalories(after.Calories);
        if (FillGap && Read(after) is double value)
            return $"{Field.Name} {DiaryTargets.Format(value, Field.Unit)} · {NutritionQuality.Count(after)}/{NutritionQuality.Fields.Length} fields";
        if (Improvement(before, after) is not double gap) return "Difference unavailable";
        if (Math.Abs(gap) < 1e-8) return $"Same {Field.Name.ToLowerInvariant()}";
        return $"{DiaryTargets.Format(Math.Abs(gap), Field.Unit)} {((gap > 0) == Higher ? "more" : "less")}"
            + (Field == Calories ? "" : $" {Field.Name.ToLowerInvariant()}");
    }
}

internal sealed record SwapTarget(DiaryEntry Original, EntryDestination Destination, ScanMeal? Builder = null, int Index = -1)
{
    internal string? Token { get; } = Builder?.Token;
    internal RecipeSwapBatch? Batch { get; init; }
    internal bool Planning => Destination == EntryDestination.Draft;
    internal string Location => Builder != null ? "Meal Builder" : Planning ? "Meal plan" : "Diary";
    internal string Context => Batch != null ? $"Recipe · {Recipe.DescribeServings(Batch.Servings)} · Whole batch"
        : $"{Location} · {Original.Meal} · {Original.Day:MMM d}";

    internal static SwapTarget ForBuilder(ScanMeal list, int index) =>
        new(list.Items[index].Entry(list.Day, list.Meal), list.Destination, list, index);
}

internal sealed record SwapOption(FoodChoice Choice, ScanPortion Portion, bool Matched, bool Favorite,
    double Improvement, string Difference, string? Warning)
{
    public string Name => Choice.Name;
    public string Source => (Favorite ? "★  " : "") + Choice.Source;
    public string Serving => Portion.Entry(default, "").PortionDescription ?? Choice.Serving;
    public string Summary => $"{Serving}  ·  {Difference}";
    public bool OnHand { get; init; }
    public bool HasWarning => Warning != null;
    public string? Notice => Warning;
}

internal sealed record SwapLine(string Name, string Unit, LoggedNutrient Old, LoggedNutrient New)
{
    public string Metric => Name;
    public string Before => Format(Old);
    public string After => Format(New);
    private string Format(LoggedNutrient amount) => amount.Subtotal is double n
        ? DiaryTargets.Format(n, Unit) + (amount.IsComplete ? "" : "*") : "—";
    public bool Incomplete => !Old.IsComplete || !New.IsComplete;
    public string Change => !Incomplete && Old.Subtotal is double a && New.Subtotal is double b
        ? (Math.Abs(a - b) < 0.005 ? "0" : (b > a ? "+" : "−") + NutritionFact.FormatNumber(Math.Abs(b - a))) : "—";

    internal static IEnumerable<DiaryNutrient> Fields(IEnumerable<DiaryNutrient> tracked, HealthAdvisorSettings advisor)
    {
        List<DiaryNutrient> fields = [SwapGoal.Calories, .. DiaryNutrient.Macros];
        fields.AddRange(SwapGoal.All.Select(g => g.Field).OfType<DiaryNutrient>());
        fields.AddRange(tracked);
        if (advisor.Kidney.Enabled) fields.AddRange(DiaryNutrient.Optional.Where(n => n.Name is "Potassium" or "Phosphorus"));
        return fields.DistinctBy(f => f.Name);
    }
}

internal sealed record SwapContext(SwapTarget Target, DiaryEntry[] Rest, DiaryTargets Targets,
    HealthAdvisorSettings Advisor, DiaryNutrient[] Tracked, ProblemFood[] Problems, int Generation)
{
    private readonly HashSet<string> marked = Problems.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
    private readonly HashSet<string> blockedNames = Problems.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
    internal DiaryEntry Original => Target.Original;
    internal PersonalGoal[] Goals { get; init; } = [];
    internal RecipeSwapStock? Stock { get; init; }
    internal double Scale(bool whole) => !whole && Target.Batch is { } batch ? 1 / batch.Servings : 1;
    internal bool SameAs(SwapContext next) => Generation == next.Generation && Targets == next.Targets && Advisor == next.Advisor
        && Goals.SequenceEqual(next.Goals) && Rest.SequenceEqual(next.Rest) && Problems.SequenceEqual(next.Problems) && Tracked.SequenceEqual(next.Tracked);

    // Prefer the food noun in a packaged name to the manufacturer's name.
    private static readonly HashSet<string> Kinds =
    [
        "bread", "cereal", "yogurt", "oatmeal", "granola", "cracker", "chip", "soup", "juice", "milk", "cheese",
        "coffee", "tea", "soda", "pasta", "noodle", "rice", "pizza", "butter", "sauce", "cookie", "bar",
        "chicken", "beef", "turkey", "salmon", "tuna", "egg", "bean", "lentil", "tofu", "bacon", "ham", "sausage"
    ];

    internal static string Seed(string name)
    {
        string[] words = FoodCatalog.CatalogWords(name.Split(',')[0]);
        return words.LastOrDefault(Kinds.Contains) ?? words.FirstOrDefault(w => w.Length >= 3 && w.Any(char.IsLetter)) ?? "";
    }

    // A gram weight and a liquid volume are never interchangeable. A missing
    // measurement falls back to an explicit reference portion, never an inferred ratio.
    internal (double Amount, PortionUnit Unit, bool Matched) Start(FoodChoice choice)
    {
        var details = Original.Nutrition.Details;
        double? mass = Original.Grams ?? Original.Quantity * details.ServingMeasurements?.Weight;
        double? volume = Original.Quantity * details.ProductSource?.MillilitresPerServing;
        if (choice.Unit == "g" && ServingMeasurements.PositiveAmount(mass) is double grams)
            return (grams, PortionUnit.Grams, true);
        if (choice.Unit == "mL" && ServingMeasurements.PositiveAmount(volume / choice.Size) is double count)
            return (count, PortionUnit.Servings, true);
        return choice.Catalog != null ? (100, PortionUnit.Grams, false) : (1, PortionUnit.Servings, false);
    }

    internal static ScanPortion? Portion(FoodChoice choice, double amount, PortionUnit unit)
    {
        if (ServingMeasurements.PositiveAmount(amount) == null || amount > 1_000_000) return null;
        if (choice.Catalog is { } food)
            return unit == PortionUnit.Grams
                ? new ScanPortion(new RecipeIngredient(food.Name, amount, null, food.Id, food.Per100Grams.ForGrams(amount))) : null;
        if (unit == PortionUnit.Grams && choice.Unit != "g") return null;
        if (choice.Product is { Barcode: not null } label)
            return new ScanPortion(label, amount, unit);
        // Offline branded foods can lack a barcode. Preserve their FDC identity
        // without creating a barcode-only draft that can't be restored.
        var basis = choice.Custom?.ForRecipe() ?? choice.Product!.ForRecipe();
        return basis.ForPortion(amount, unit) is { IsValid: true } adjusted ? new ScanPortion(adjusted) : null;
    }

    internal bool Eligible(DiaryEntry entry)
    {
        if (entry.HasLeftover || !entry.HasPortion || string.IsNullOrWhiteSpace(entry.Name)
            || entry.Nutrition.Details.ProductSource is { Discontinued: true }
            || blockedNames.Contains(entry.Name.Trim()) || ProblemFood.KeyFor(entry) is string key && marked.Contains(key)
            || FoodFavorite.ForEntry(entry) is { } identity && FoodFavorite.ForEntry(Original) == identity
            || Original.Nutrition.Details.ProductSource?.Barcode is string code && code == entry.Nutrition.Details.ProductSource?.Barcode)
            return false;
        if (entry.Serving == "USDA reference amount (100 units)") return false;
        return !Advisor.Labels.Enabled ||
            !PackageLabelReview.Create(Advisor.Labels, entry.Nutrition.Details).Checks.Any(c => c.IsAlert);
    }

    internal PlanReview Checks(DiaryEntry next) =>
        Target.Batch is { } batch
            ? RecipeSwapBatch.Review(Rest.Append(next), batch.Servings, batch.RecipeId, Advisor, marked, blockedNames)
            : PlanReview.Create(new([next], Rest, Targets), Advisor, marked);

    internal bool NeedsLabel(DiaryEntry candidate) => Advisor.Labels.Enabled
        && NutritionDetails.NormalizeIngredients(candidate.Nutrition.Details.Ingredients) == null;

    internal SwapOption[] Rank(IEnumerable<FoodChoice> foods, SwapGoal goal, IReadOnlySet<FoodFavorite> favorites,
        CancellationToken token = default)
    {
        var options = new List<SwapOption>();
        foreach (var food in foods.DistinctBy(f => f.Key))
        {
            token.ThrowIfCancellationRequested();
            var start = Start(food);
            var portion = Portion(food, start.Amount, start.Unit);
            if (portion == null) continue;
            var entry = portion.Entry(Original.Day, Original.Meal);
            if (goal.Improvement(Original.Nutrition, entry.Nutrition) is not double gain
                || goal.Field != null && (goal.Personal != null ? gain <= 1e-9 : gain < 0.005) || !Eligible(entry)) continue;
            var alerts = Checks(entry).Alerts.Count;
            string? warning = alerts > 0 ? $"Health Advisor · {alerts} to review"
                : NeedsLabel(entry) ? "Ingredients unavailable · check label" : null;
            var difference = goal.Difference(Original.Nutrition, entry.Nutrition);
            if (Target.Batch != null) difference += " per batch";
            options.Add(new(food, portion, start.Matched, favorites.Contains(food.Key), gain, difference, warning)
                { OnHand = Stock?.For(entry, Rest)?.Ready == true });
        }
        return options.OrderBy(o => o.HasWarning).ThenByDescending(o => o.Matched)
            .ThenByDescending(o => goal.FillGap || goal.Personal != null ? o.Improvement : 0)
            .ThenByDescending(o => o.OnHand)
            .ThenByDescending(o => o.Favorite).ThenByDescending(o => o.Improvement).Take(25).ToArray();
    }

    internal SwapLine[] Compare(DiaryEntry next, bool wholeDay, DiaryNutrient? include = null)
    {
        var others = wholeDay || Target.Batch != null ? Rest : Rest.Where(f => f.Meal == Original.Meal).ToArray();
        var before = others.Append(Original).ToArray();
        var after = others.Append(next).ToArray();
        var fields = SwapLine.Fields(Tracked, Advisor);
        if (include != null) fields = fields.Prepend(include).DistinctBy(f => f.Name);
        return fields.Select(f => new SwapLine(f.Name, f.Unit,
            Total(before, f), Total(after, f))).ToArray();

        LoggedNutrient Total(DiaryEntry[] rows, DiaryNutrient field)
        {
            var value = LoggedNutrient.ForDay(rows, field.Read);
            if (Target.Batch == null) return value;
            // Keep missing totals unknown, just like Recipe.Total and the saved Nutrition Facts.
            return value.IsComplete ? value with { KnownTotal = value.KnownTotal * Scale(wholeDay) }
                : new(0, 0, value.EntryCount);
        }
    }
}
