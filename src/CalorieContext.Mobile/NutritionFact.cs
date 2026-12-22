using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed record NutritionFact(string Name, string Unit, Func<Nutrition, double?> Read,
    double? DailyValue = null, bool Emphasis = false, int Indent = 0)
{
    internal (string Key, Func<NutritionDetails, double?, NutritionDetails> Set)? Input { get; init; }
    // Some Canadian rows show the components separately but have just one % DV.
    internal Func<NutritionDetails, string>? ComponentAmounts { get; init; }

    // FDA Daily Value reference amounts for the U.S. Nutrition Facts label.
    internal static readonly NutritionFact[] Main =
    [
        new("Total Fat", "g", n => n.Fat, 78, Emphasis: true),
        new("Saturated Fat", "g", n => n.Details.SaturatedFat, 20, Indent: 1)
        {
            Input = (nameof(NutritionDetails.SaturatedFat), (d, amount) => d with { SaturatedFat = amount })
        },
        new("Trans Fat", "g", n => n.Details.TransFat, Indent: 1)
        {
            Input = (nameof(NutritionDetails.TransFat), (d, amount) => d with { TransFat = amount })
        },
        new("Cholesterol", "mg", n => n.Details.Cholesterol, 300, Emphasis: true)
        {
            Input = (nameof(NutritionDetails.Cholesterol), (d, amount) => d with { Cholesterol = amount })
        },
        new("Sodium", "mg", n => n.Details.Sodium, 2300, Emphasis: true)
        {
            Input = (nameof(NutritionDetails.Sodium), (d, amount) => d with { Sodium = amount })
        },
        new("Total Carbohydrate", "g", n => n.Carbs, 275, Emphasis: true),
        new("Dietary Fiber", "g", n => n.Details.Fiber, 28, Indent: 1)
        {
            Input = (nameof(NutritionDetails.Fiber), (d, amount) => d with { Fiber = amount })
        },
        new("Total Sugars", "g", n => n.Details.TotalSugars, Indent: 1)
        {
            Input = (nameof(NutritionDetails.TotalSugars), (d, amount) => d with { TotalSugars = amount })
        },
        new("Added Sugars", "g", n => n.Details.AddedSugars, 50, Indent: 2)
        {
            Input = (nameof(NutritionDetails.AddedSugars), (d, amount) => d with { AddedSugars = amount })
        },
        new("Protein", "g", n => n.Protein, Emphasis: true)
    ];

    internal static readonly NutritionFact[] VitaminsAndMinerals =
    [
        new("Vitamin D", "mcg", n => n.Details.VitaminD, 20)
        {
            Input = (nameof(NutritionDetails.VitaminD), (d, amount) => d with { VitaminD = amount })
        },
        new("Calcium", "mg", n => n.Details.Calcium, 1300)
        {
            Input = (nameof(NutritionDetails.Calcium), (d, amount) => d with { Calcium = amount })
        },
        new("Iron", "mg", n => n.Details.Iron, 18)
        {
            Input = (nameof(NutritionDetails.Iron), (d, amount) => d with { Iron = amount })
        },
        new("Potassium", "mg", n => n.Details.Potassium, 4700)
        {
            Input = (nameof(NutritionDetails.Potassium), (d, amount) => d with { Potassium = amount })
        },
        new("Phosphorus", "mg", n => n.Details.Phosphorus, 1250)
        {
            Input = (nameof(NutritionDetails.Phosphorus), (d, amount) => d with { Phosphorus = amount })
        },
        new("Magnesium", "mg", n => n.Details.Magnesium, 420)
        {
            Input = (nameof(NutritionDetails.Magnesium), (d, amount) => d with { Magnesium = amount })
        },
        new("Zinc", "mg", n => n.Details.Zinc, 11)
        {
            Input = (nameof(NutritionDetails.Zinc), (d, amount) => d with { Zinc = amount })
        },
        new("Selenium", "mcg", n => n.Details.Selenium, 55)
        {
            Input = (nameof(NutritionDetails.Selenium), (d, amount) => d with { Selenium = amount })
        },
        new("Vitamin C", "mg", n => n.Details.VitaminC, 90)
        {
            Input = (nameof(NutritionDetails.VitaminC), (d, amount) => d with { VitaminC = amount })
        },
        new("Vitamin B12", "mcg", n => n.Details.VitaminB12, 2.4)
        {
            Input = (nameof(NutritionDetails.VitaminB12), (d, amount) => d with { VitaminB12 = amount })
        },
        // The FDA’s folate Daily Value applies to dietary folate equivalents.
        new("Total Folate", "mcg", n => n.Details.TotalFolate)
        {
            Input = (nameof(NutritionDetails.TotalFolate), (d, amount) => d with { TotalFolate = amount })
        },
        new("Copper", "mg", n => n.Details.Copper, 0.9)
        {
            Input = (nameof(NutritionDetails.Copper), (d, amount) => d with { Copper = amount })
        },
        new("Manganese", "mg", n => n.Details.Manganese, 2.3)
        {
            Input = (nameof(NutritionDetails.Manganese), (d, amount) => d with { Manganese = amount })
        }
    ];

    internal bool ApplyInput(string? text, Nutrition original, ref NutritionDetails details)
    {
        if (Input is not { } input)
            return false;
        bool valid = Nutrition.TryParseOptionalAmount(text, Read(original), out var amount);
        details = input.Set(details, amount);
        return valid;
    }

    internal (string Amount, string Percent) Format(Nutrition? portion)
    {
        if (portion is not Nutrition nutrition)
            return ("—", "");

        double? amount = Read(nutrition);
        string percent = "";
        if (DailyValue is double reference && amount is double value && value >= 0)
        {
            double fraction = value / reference;
            percent = fraction is > 0 and < 0.01 ? "<1%" : fraction.ToString("0%", CultureInfo.CurrentCulture);
        }
        string text = ComponentAmounts?.Invoke(nutrition.Details)
            ?? (amount.HasValue ? DiaryTargets.Format(amount.Value, Unit) : "—");
        return (text, percent);
    }

    internal static string FormatNumber(double? amount) => amount?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";
}

// Only the displayed label varies by catalog. Editing, storage, food comparisons and
// recipe calculations always use the individual nutrient fields above.
internal sealed record NutritionFactsLayout(NutritionFact[] Main, NutritionFact[] Additional, bool Canadian)
{
    private static readonly NutritionFactsLayout Us = new(NutritionFact.Main, NutritionFact.VitaminsAndMinerals, false);

    // Health Canada, Table of daily values (2022), general population, parts 1 and 2.
    // https://www.canada.ca/en/health-canada/services/technical-documents-labelling-requirements/table-daily-values/nutrition-labelling.html
    private static readonly NutritionFactsLayout Canada = new(
    [
        new("Fat", "g", n => n.Fat, 75, Emphasis: true),
        new("Saturated", "g", n => n.Details.SaturatedFat + n.Details.TransFat, 20, Indent: 1)
        {
            // A missing component prevents a combined percentage, even when the other is zero.
            ComponentAmounts = d => $"{Grams(d.SaturatedFat)}\n+ Trans {Grams(d.TransFat)}"
        },
        new("Carbohydrate", "g", n => n.Carbs, Emphasis: true),
        new("Fibre", "g", n => n.Details.Fiber, 28, Indent: 1),
        new("Sugars", "g", n => n.Details.TotalSugars, 100, Indent: 1)
        {
            ComponentAmounts = d => d.AddedSugars.HasValue
                ? $"{Grams(d.TotalSugars)}\nAdded sugars {Grams(d.AddedSugars)}" : Grams(d.TotalSugars)
        },
        new("Protein", "g", n => n.Protein, Emphasis: true),
        new("Cholesterol", "mg", n => n.Details.Cholesterol, Emphasis: true),
        new("Sodium", "mg", n => n.Details.Sodium, 2300, Emphasis: true),
        new("Potassium", "mg", n => n.Details.Potassium, 3400),
        new("Calcium", "mg", n => n.Details.Calcium, 1300),
        new("Iron", "mg", n => n.Details.Iron, 18)
    ],
    // The remaining minerals and vitamins have the same references. As in the U.S.
    // list, total folate cannot be used as dietary folate equivalents.
    NutritionFact.VitaminsAndMinerals.Where(f => f.Input?.Key is not
        (nameof(NutritionDetails.Potassium) or nameof(NutritionDetails.Calcium) or nameof(NutritionDetails.Iron))).ToArray(),
    true);

    private static string Grams(double? amount) => amount.HasValue ? DiaryTargets.Format(amount.Value, "g") : "—";

    internal static NutritionFactsLayout For(Nutrition? portion, CatalogSource? sourceWhenEmpty = null) =>
        (portion.HasValue ? portion.Value.Details.CatalogSource : sourceWhenEmpty) == CatalogSource.CanadianNutrientFile
            ? Canada : Us;
}
