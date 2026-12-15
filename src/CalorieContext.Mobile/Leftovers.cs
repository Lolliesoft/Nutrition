namespace CalorieContext.Mobile;

internal sealed record LeftoverRequest(double Servings, PantryLocation Location, DateOnly? BestBefore)
{
    internal string Id { get; } = Guid.NewGuid().ToString("N");
}

// Keep a snapshot of the cooked food. A recipe may change or disappear before a portion is eaten.
internal sealed record LeftoverBatch(string Id, string Name, DateOnly Cooked, double Saved, double Remaining,
    PantryLocation Location, DateOnly? BestBefore, Nutrition PerServing)
{
    internal ServingMeasurements Measurements => PerServing.Details.ServingMeasurements.GetValueOrDefault();
    // Calculated from the drafts in the same database snapshot. Remaining is physical stock.
    internal double Reserved { get; init; }
    internal int PlanCount { get; init; }
    internal string? Schedule { get; init; }
    internal double Available => IngredientCheck.Difference(Remaining, Reserved);
    internal double FreeFor(DiaryEntry? editing) => editing is null ? Available
        : Math.Min(Remaining, Available + PlannedServings(editing));

    internal double PlannedServings(DiaryEntry draft)
    {
        if (draft.LeftoverId != Id || (draft.Grams is null) == (draft.Quantity is null)
            || Measurements.Convert((draft.Grams ?? draft.Quantity)!.Value,
                draft.Grams.HasValue ? PortionUnit.Grams : PortionUnit.Servings, PortionUnit.Servings) is not double count)
            throw new InvalidDataException("A planned leftover portion has an invalid amount.");
        return count;
    }

    internal LeftoverPortion? FreePortion(double amount, PortionUnit unit, DiaryEntry? editing = null) =>
        (this with { Remaining = FreeFor(editing) }).Portion(amount, unit);

    internal DiaryEntry ForPlan(LeftoverPortion portion, DateOnly day, string meal)
    {
        var entry = ForDiary(portion, day, meal) with { LeftoverId = Id };
        // Always use the persisted quantity as the basis, including after a grams round-trip.
        return entry with { Nutrition = PerServing.Scale(PlannedServings(entry)) };
    }

    internal string AvailableLabel => Available == 0 ? "Fully planned" : $"{Describe(Available)} available";
    internal string ReservedLabel => $"{Recipe.DescribeServings(Reserved)} reserved · {Quantity}";
    public string Quantity => $"{Describe(Remaining)} left";
    public string Storage => $"{Location} · Cooked {Cooked:MMM d, yyyy}";
    public string Energy => $"{Nutrition.FormatCalories(PerServing.Calories)} per serving";
    public bool HasDate => BestBefore.HasValue;
    public string? DateLabel => BestBefore is DateOnly date
        ? date < DateOnly.FromDateTime(DateTime.Today) ? $"Past date · {date:MMM d, yyyy}" : $"Best before {date:MMM d, yyyy}"
        : null;

    internal string Describe(double count) => Recipe.DescribeServings(count) +
        (Measurements.Weight is double grams ? $" · {Nutrition.FormatGrams(grams * count)}" : "");

    internal static LeftoverBatch? Create(PantryCookPreview cook, LeftoverRequest request)
    {
        if (request.Servings > cook.Servings)
            return null;
        var recipe = cook.Recipe;
        var nutrition = recipe.ForPortion(recipe.BatchNutrition, 1, PortionUnit.Servings);
        if (recipe.GramsPerServing is double grams)
            nutrition = nutrition with { Details = nutrition.Details with { ServingMeasurements = new(grams, null) } };
        var batch = new LeftoverBatch(request.Id, recipe.Name, cook.Today, request.Servings, request.Servings,
            request.Location, request.BestBefore, nutrition);
        return batch.IsValid ? batch : null;
    }

    internal bool IsValid => Guid.TryParseExact(Id, "N", out _)
        && !string.IsNullOrWhiteSpace(Name) && Name.Length <= Recipe.MaxNameLength
        && ServingMeasurements.PositiveAmount(Saved).HasValue
        && ServingMeasurements.PositiveAmount(Remaining).HasValue && Remaining <= Saved
        && Enum.IsDefined(Location) && !(BestBefore < Cooked)
        && (PerServing.Details.ServingMeasurements is null ||
            (Measurements.ServingsPerPackage is null && Measurements.Weight is double grams
                && ServingMeasurements.PositiveAmount(grams * Saved).HasValue))
        && PerServing.Details is { RecipeId: null, CustomFoodId: null, ProductSource: null, CatalogSource: null }
        && ValidNutrition(PerServing) && ValidNutrition(PerServing.Scale(Saved));

    private static bool ValidNutrition(Nutrition n) =>
        Valid(n.Calories) && Valid(n.Details.Oxalate) && NutritionFact.Main.All(f => Valid(f.Read(n)))
        && NutritionFact.VitaminsAndMinerals.All(f => Valid(f.Read(n)));

    private static bool Valid(double? value) => value is null || (double.IsFinite(value.Value) && value >= 0);

    internal LeftoverPortion? Portion(double amount, PortionUnit unit)
    {
        if (!Enum.IsDefined(unit) || Measurements.Convert(amount, unit, PortionUnit.Servings) is not double servings
            || IngredientCheck.Difference(servings, Remaining) > 0)
            return null;

        // Allow only rounding noise when converting the entire remainder back from cooked grams.
        double left = IngredientCheck.Difference(Remaining, servings);
        if (left == Remaining)
            return null;
        if (left == 0)
        {
            servings = Remaining;
            amount = Measurements.Convert(servings, PortionUnit.Servings, unit)!.Value;
        }
        return new(amount, unit, left, PerServing.Scale(servings));
    }

    internal DiaryEntry ForDiary(LeftoverPortion portion, DateOnly day, string meal)
    {
        bool grams = portion.Unit == PortionUnit.Grams;
        return new DiaryEntry(0, day, meal, Name, grams ? portion.Amount : null, null, portion.Nutrition)
        {
            Serving = "1 serving",
            Quantity = grams ? null : portion.Amount
        };
    }
}

internal sealed record LeftoverPortion(double Amount, PortionUnit Unit, double Remaining, Nutrition Nutrition);
