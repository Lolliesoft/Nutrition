using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum RecipePortionUnit { Servings, Grams }

internal sealed record RecipeIngredient(string Name, double Amount, string? Serving, int? FoodId, Nutrition Nutrition)
{
    public string Portion => Describe(Amount);
    public string Energy => Nutrition.FormatCalories(Nutrition.Calories);
    internal bool UsesGrams => Serving is null;

    internal string Describe(double amount) => Serving is null
        ? $"{NutritionFact.FormatNumber(amount)} g" : DiaryEntry.DescribeServing(Serving, amount)!;

    internal RecipeIngredient Resize(double amount) => this with { Amount = amount, Nutrition = Nutrition.Scale(amount / Amount) };

    internal bool IsValid => !string.IsNullOrWhiteSpace(Name) && EnergyBalance.Known(Amount) is > 0
        && (Serving is null || !string.IsNullOrWhiteSpace(Serving));
}

internal sealed record Recipe(string Id, string Name, double Servings, double? CookedGrams, IReadOnlyList<RecipeIngredient> Ingredients)
{
    internal const int MaxNameLength = 150;

    internal double? GramsPerServing => CookedGrams / Servings;
    public string Yield => CookedGrams is double weight
        ? $"{DescribeServings(Servings)} · {Nutrition.FormatGrams(weight)}" : DescribeServings(Servings);
    public string EnergyPerServing => $"{Nutrition.FormatCalories(ForPortion(BatchNutrition, 1, RecipePortionUnit.Servings).Calories)} per serving";
    internal Nutrition BatchNutrition => Total(Ingredients);

    internal static string DescribeServings(double count) => $"{NutritionFact.FormatNumber(count)} {(count == 1 ? "serving" : "servings")}";

    internal bool IsValid => Guid.TryParseExact(Id, "N", out _) && Name.Trim().Length is > 0 and <= MaxNameLength
        && EnergyBalance.Known(Servings) is > 0 && (CookedGrams is null || EnergyBalance.Known(CookedGrams) is > 0)
        && Ingredients.Count > 0 && Ingredients.All(ingredient => ingredient.IsValid);

    internal Nutrition ForPortion(Nutrition batch, double amount, RecipePortionUnit unit)
    {
        double basis = unit == RecipePortionUnit.Grams
            ? CookedGrams ?? throw new InvalidOperationException("A cooked weight is needed for gram portions.") : Servings;
        return batch.Scale(amount / basis);
    }

    internal DiaryEntry ForDiary(DateOnly day, string meal, Nutrition batch, double amount, RecipePortionUnit unit)
    {
        var portion = ForPortion(batch, amount, unit);
        bool byWeight = unit == RecipePortionUnit.Grams;
        return new DiaryEntry(0, day, meal, Name, byWeight ? amount : null, null, portion with
        {
            Details = portion.Details with { RecipeId = Id }
        })
        {
            Serving = byWeight ? null : "1 serving",
            Quantity = byWeight ? null : amount
        };
    }

    internal static Nutrition Total(IReadOnlyList<RecipeIngredient> ingredients)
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
        };

        double? Sum(Func<Nutrition, double?> field)
        {
            double total = 0;
            foreach (var ingredient in ingredients)
            {
                var amount = EnergyBalance.Known(field(ingredient.Nutrition));
                if (amount is not >= 0)
                    return null;
                total += amount.Value;
            }
            return EnergyBalance.Known(total);
        }
    }
}
