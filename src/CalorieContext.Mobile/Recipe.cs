using CalorieContext.Core;
using System.Text.Json.Serialization;

namespace CalorieContext.Mobile;

internal sealed record RecipeIngredient(string Name, double Amount, string? Serving, int? FoodId, Nutrition Nutrition)
{
    [JsonIgnore] public string Portion => UsesGrams ? $"{NutritionFact.FormatNumber(Amount)} g" : DiaryEntry.DescribeServing(Serving, Amount)!;
    [JsonIgnore] public string Energy => Nutrition.FormatCalories(Nutrition.Calories);
    [JsonIgnore] public string? MissingNutrition => RecipeCoverage.Missing(this);
    [JsonIgnore] public bool Incomplete => MissingNutrition is not null;
    [JsonInclude]
    internal PortionUnit Unit { get; init; } = Serving is null ? PortionUnit.Grams : PortionUnit.Servings;
    internal bool UsesGrams => Unit == PortionUnit.Grams;
    internal ServingMeasurements Measurements => Serving is null ? default : Nutrition.Details.ServingMeasurements.GetValueOrDefault();
    internal bool IsValid => !string.IsNullOrWhiteSpace(Name) && EnergyBalance.Known(Amount) is > 0
        && (Serving is null ? UsesGrams : !string.IsNullOrWhiteSpace(Serving) && (!UsesGrams || Measurements.Weight.HasValue));

    internal RecipeIngredient? ForPortion(double amount, PortionUnit unit)
    {
        if (Measurements.Convert(amount, unit, Unit) is not double inRecordedUnit
            || ServingMeasurements.PositiveAmount(inRecordedUnit / Amount) is not double factor)
            return null;
        return this with { Amount = amount, Unit = unit, Nutrition = Nutrition.Scale(factor) };
    }
}

internal sealed record Recipe(string Id, string Name, double Servings, double? CookedGrams, IReadOnlyList<RecipeIngredient> Ingredients)
{
    internal const int MaxNameLength = 150;
    internal RecipeReference? Reference { get; init; }
    internal RecipeInfo Info { get; init; } = RecipeInfo.Empty;
    internal string Directions => Info.Directions ?? Reference?.Directions ?? "";

    internal double? GramsPerServing => CookedGrams / Servings;
    public string Yield => CookedGrams is double weight
        ? $"{DescribeServings(Servings)} · {Nutrition.FormatGrams(weight)}" : DescribeServings(Servings);
    public string EnergyPerServing => $"{Nutrition.FormatCalories(ForPortion(BatchNutrition, 1, PortionUnit.Servings).Calories)} per serving";
    internal Nutrition BatchNutrition => Total(Ingredients);

    internal Recipe AsVariation(string name) =>
        this with { Id = Guid.NewGuid().ToString("N"), Name = name.Trim(), Ingredients = Ingredients.ToArray() };

    internal static string DescribeServings(double count) => $"{NutritionFact.FormatNumber(count)} {(count == 1 ? "serving" : "servings")}";

    internal bool IsValid => Guid.TryParseExact(Id, "N", out _) && Name.Trim().Length is > 0 and <= MaxNameLength
        && EnergyBalance.Known(Servings) is > 0 && (CookedGrams is null || EnergyBalance.Known(CookedGrams) is > 0)
        && Ingredients.Count > 0 && Ingredients.All(ingredient => ingredient.IsValid)
        && Info.IsValid && (Reference is null || Reference.IsValid);

    internal Recipe? ScaleToServings(double servings)
    {
        if (ServingMeasurements.PositiveAmount(servings) is null
            || ServingMeasurements.PositiveAmount(servings / Servings) is not double factor
            || !double.IsFinite(1 / servings))
            return null;

        double? cookedGrams = CookedGrams * factor;
        if (cookedGrams.HasValue && ServingMeasurements.PositiveAmount(cookedGrams) is null)
            return null;

        var ingredients = new RecipeIngredient[Ingredients.Count];
        for (int index = 0; index < ingredients.Length; index++)
        {
            var original = Ingredients[index];
            double amount = original.Amount * factor;
            var nutrition = original.Nutrition.Scale(factor);
            if (ServingMeasurements.PositiveAmount(amount) is null || !HasFiniteAmounts(nutrition))
                return null;
            ingredients[index] = original with { Amount = amount, Nutrition = nutrition };
        }
        return this with { Servings = servings, CookedGrams = cookedGrams, Ingredients = ingredients };
    }

    internal static bool HasFiniteAmounts(Nutrition nutrition) =>
        IsFinite(nutrition.Calories) && IsFinite(nutrition.Details.Oxalate)
        && NutritionFact.Main.All(fact => IsFinite(fact.Read(nutrition)))
        && NutritionFact.VitaminsAndMinerals.All(fact => IsFinite(fact.Read(nutrition)));

    private static bool IsFinite(double? amount) => !amount.HasValue || double.IsFinite(amount.Value);

    internal Nutrition ForPortion(Nutrition batch, double amount, PortionUnit unit)
    {
        double basis = unit == PortionUnit.Grams
            ? CookedGrams ?? throw new InvalidOperationException("A cooked weight is needed for gram portions.") : Servings;
        return batch.Scale(amount / basis);
    }

    internal DiaryEntry ForDiary(DateOnly day, string meal, Nutrition batch, double amount, PortionUnit unit)
    {
        var portion = ForPortion(batch, amount, unit);
        bool byWeight = unit == PortionUnit.Grams;
        // The cooked yield belongs to the portion as logged. Later edits must
        // still work after the user changes or deletes the library recipe.
        var weight = ServingMeasurements.PositiveAmount(GramsPerServing);
        return new DiaryEntry(0, day, meal, Name, byWeight ? amount : null, null, portion with
        {
            Details = portion.Details with
            {
                RecipeId = Id,
                ServingMeasurements = weight.HasValue ? new ServingMeasurements(weight, null) : null
            }
        })
        {
            Serving = byWeight && !weight.HasValue ? null : "1 serving",
            Quantity = byWeight ? null : amount
        };
    }

    internal bool MatchesPortion(DiaryEntry entry, Nutrition batch)
    {
        if ((entry.Grams ?? entry.Quantity) is not double amount || entry.Grams.HasValue && !CookedGrams.HasValue)
            return false;
        var expected = ForDiary(entry.Day, entry.Meal, batch, amount,
            entry.Grams.HasValue ? PortionUnit.Grams : PortionUnit.Servings).Nutrition;
        // Earlier drafts did not save the conversion. Compare their recorded
        // nutrition as before, without giving old entries a guessed serving size.
        if (entry.Nutrition.Details.ServingMeasurements == null)
            expected = expected with { Details = expected.Details with { ServingMeasurements = null } };
        return entry.Nutrition == expected;
    }

    internal DiaryEntry[] IngredientEntries(DateOnly day, string meal, double servings)
    {
        double factor = servings / Servings;
        return Ingredients.Select(i => new DiaryEntry(0, day, meal, i.Name,
            i.UsesGrams ? i.Amount * factor : null, i.FoodId, i.Nutrition.Scale(factor))
        {
            Serving = i.Serving, Quantity = i.UsesGrams ? null : i.Amount * factor
        }).ToArray();
    }

    internal DiaryEntry? ForPlannedMeal(DateOnly day, string meal, Nutrition batch, double servings)
    {
        if (string.IsNullOrWhiteSpace(meal) || ServingMeasurements.PositiveAmount(servings / Servings) is null)
            return null;

        var entry = ForDiary(day, meal, batch, servings, PortionUnit.Servings);
        return HasFiniteAmounts(entry.Nutrition) ? entry : null;
    }

    internal static Nutrition Total(IReadOnlyList<RecipeIngredient> ingredients) =>
        TotalOf(ingredients, ingredient => ingredient.Nutrition);

    internal static Nutrition TotalOf<T>(IReadOnlyList<T> ingredients, Func<T, Nutrition> nutrition)
    {
        if (ingredients.Count == 0)
            return default;
        return new Nutrition(Sum(n => n.Calories), Sum(n => n.Protein), Sum(n => n.Carbs), Sum(n => n.Fat))
        {
            Details = new NutritionDetails(
                Sum(n => n.Details.SaturatedFat), Sum(n => n.Details.TransFat), Sum(n => n.Details.Cholesterol),
                Sum(n => n.Details.Sodium), Sum(n => n.Details.Fiber), Sum(n => n.Details.TotalSugars),
                Sum(n => n.Details.AddedSugars), Sum(n => n.Details.VitaminD), Sum(n => n.Details.Calcium),
                Sum(n => n.Details.Iron), Sum(n => n.Details.Potassium), Sum(n => n.Details.Phosphorus),
                Sum(n => n.Details.Magnesium), Sum(n => n.Details.Zinc), Sum(n => n.Details.Selenium))
            {
                VitaminC = Sum(n => n.Details.VitaminC),
                VitaminB12 = Sum(n => n.Details.VitaminB12),
                TotalFolate = Sum(n => n.Details.TotalFolate),
                Copper = Sum(n => n.Details.Copper),
                Manganese = Sum(n => n.Details.Manganese)
            }
        };

        double? Sum(Func<Nutrition, double?> field)
        {
            double total = 0;
            foreach (var ingredient in ingredients)
            {
                var amount = EnergyBalance.Known(field(nutrition(ingredient)));
                if (amount is not >= 0)
                    return null;
                total += amount.Value;
            }
            return EnergyBalance.Known(total);
        }
    }
}
