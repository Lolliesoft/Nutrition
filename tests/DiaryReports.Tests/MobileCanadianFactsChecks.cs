using CalorieContext.Mobile;

internal static class MobileCanadianFactsChecks
{
    internal static void Run()
    {
        var portion = new Nutrition(210, 10, 29, 6)
        {
            Details = new(1, 0.2, 0, 345, 4, 7, null, 2, 130, 1.8, 340, null)
            {
                CatalogSource = CatalogSource.CanadianNutrientFile,
                TotalFolate = 40
            }
        };
        var canada = NutritionFactsLayout.For(portion);
        Require(canada.Canadian && NutritionFactsLayout.For(null, CatalogSource.CanadianNutrientFile).Canadian,
            "Canadian references stay in place while a CNF portion is being typed.");
        NutritionFact Row(string name) => canada.Main.Concat(canada.Additional).Single(r => r.Name == name);
        Require(Row("Fat").Format(portion) == ("6 g", "8%") && Row("Fat").Format(portion.Scale(10)).Percent == "80%"
            && Row("Saturated").Format(portion) == ("1 g\n+ Trans 0.2 g", "6%")
            && Row("Carbohydrate").Format(portion) == ("29 g", "")
            && Row("Fibre").Format(portion) == ("4 g", "14%")
            && Row("Sugars").Format(portion) == ("7 g", "7%")
            && Row("Sodium").Format(portion) == ("345 mg", "15%"),
            "CNF uses the combined fat reference, total sugars and Canadian macro rows.");
        Require(Row("Potassium").Format(portion) == ("340 mg", "10%")
            && Row("Calcium").Format(portion) == ("130 mg", "10%")
            && Row("Iron").Format(portion) == ("1.8 mg", "10%")
            && Row("Vitamin D").Format(portion) == ("2 mcg", "10%")
            && Row("Total Folate").Format(portion) == ("40 mcg", ""),
            "Canadian potassium uses 3,400 mg, core minerals appear once and total folate has no DFE conversion.");

        Nutrition WithFats(double? saturated, double? trans) =>
            portion with { Details = portion.Details with { SaturatedFat = saturated, TransFat = trans } };
        Require(Row("Saturated").Format(WithFats(null, 0)) == ("—\n+ Trans 0 g", "")
            && Row("Saturated").Format(WithFats(1, null)) == ("1 g\n+ Trans —", "")
            && Row("Saturated").Format(WithFats(0, 0)).Percent == "0%"
            && Row("Saturated").Format(WithFats(21, 1)).Percent == "110%",
            "Either unknown fat prevents a combined percentage. A known zero and a percentage above 100 remain visible.");
        var corrected = portion with { Details = portion.Details with { AddedSugars = 2 } };
        Require(Row("Sugars").Format(corrected) == ("7 g\nAdded sugars 2 g", "7%"),
            "A corrected added sugar amount remains visible without changing the total sugars reference.");

        var ingredient = new RecipeIngredient("Sample", 100, null, CatalogSources.CanadianIdBase + 2, portion);
        var half = ingredient.ForPortion(50, PortionUnit.Grams)!.Nutrition;
        Require(NutritionFactsLayout.For(half).Canadian && Row("Potassium").Format(half) == ("170 mg", "5%")
            && !NutritionFactsLayout.For(Recipe.Total([ingredient])).Canadian,
            "Ingredient edits scale Canadian amounts, while aggregate recipes do not inherit a single source.");
        foreach (CatalogSource? source in new CatalogSource?[] { null, CatalogSource.UsdaSrLegacy,
            CatalogSource.UsdaFoundation, CatalogSource.UsdaFndds })
        {
            var other = corrected with { Details = corrected.Details with { CatalogSource = source } };
            var us = NutritionFactsLayout.For(other, CatalogSource.CanadianNutrientFile);
            Require(!us.Canadian
                && us.Main.Single(f => f.Name == "Saturated Fat").Format(other).Percent == "5%"
                && us.Main.Single(f => f.Name == "Added Sugars").Format(other).Percent == "4%"
                && us.Additional.Single(f => f.Name == "Potassium").Format(other).Percent == "7%",
                "Only explicit CNF sources use Canadian references. Other sources retain the separate FDA rows.");
        }
        Console.WriteLine("Canadian Nutrition Facts checks passed for source, scaling, incomplete fats, sugars and mineral references.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
