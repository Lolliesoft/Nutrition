using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record PackageLabelCheck(string Name, string Summary, string Reason, HealthReference? Reference,
    bool UsesLabel = true, bool IsAlert = false);

internal sealed record PackageLabelReview(string? Ingredients, string? Source, IReadOnlyList<PackageLabelCheck> Checks)
{
    internal static PackageLabelReview Create(HealthAdvisorSettings settings, string name, Nutrition portion,
        bool catalogFood, double? loggedSaturatedFat = null, ProductSource? productSource = null)
    {
        var details = portion.Details;
        var label = Create(settings.Labels, details, productSource);
        if (settings.Care.Conditions == CareCondition.None && !settings.Care.Safety.Enabled)
            return label;

        var evidence = new FoodHealthEvidence(label.Ingredients, FromCatalogIdentity: false)
        {
            FromUserLabel = (productSource ?? details.ProductSource?.Source) == ProductSource.MyLabels
        };
        if (label.Ingredients is null && catalogFood && details.CatalogDrink is "coffee" or "tea")
            evidence = evidence with { Ingredients = details.CatalogDrink, FromCatalogIdentity = true };
        var product = new FoodSafetyEvidence(name, label.Source ?? (catalogFood
            ? (details.CatalogSource ?? CatalogSource.UsdaSrLegacy).Label() : "Food record"),
            catalogFood ? details.CatalogCategory : null, null, null, evidence)
        {
            AddedSugars = EnergyBalance.Known(details.AddedSugars),
            IsGeneric = catalogFood
        };
        var checks = label.Checks.ToList();
        AddCareChecks(checks, settings, name, portion, evidence, product, loggedSaturatedFat);
        AddSafetyChecks(checks, settings.Care.Safety, product);
        return label with { Checks = checks };
    }

    private static void AddCareChecks(List<PackageLabelCheck> results, HealthAdvisorSettings settings, string name,
        Nutrition portion, FoodHealthEvidence evidence, FoodSafetyEvidence product, double? loggedSaturatedFat)
    {
        var profile = settings.Care.CreateProfile(settings.SaturatedFat.Enabled ? settings.SaturatedFat.Target : null);
        if (!profile.Enabled)
            return;
        var details = portion.Details;
        var food = new HealthNutrition(portion.Calories, details.SaturatedFat, details.Sodium, details.TotalSugars,
            details.Calcium, details.Fiber, portion.Fat, portion.Protein)
        {
            Carbohydrates = portion.Carbs,
            AddedSugars = details.AddedSugars,
            Cholesterol = details.Cholesterol,
            Potassium = details.Potassium,
            Phosphorus = details.Phosphorus,
            Evidence = evidence
        };
        var logged = new HealthNutrition(null, loggedSaturatedFat, null, null, null, null, null, null);
        foreach (var check in HealthAdvisor.CheckPortion(profile, logged, food, name, personalTrigger: false, product: product))
        {
            var reason = new[] { check.Reason }.Concat(check.Calculations).Concat(check.Guidance.Select(note => note.Message))
                .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct();
            results.Add(new(check.Condition, check.Label, string.Join("\n\n", reason),
                check.Guidance.SelectMany(note => note.References).FirstOrDefault(), UsesLabel: false,
                IsAlert: check.Status is PortionHealthStatus.OverTarget or PortionHealthStatus.LabelWarning));
        }
    }

    private static void AddSafetyChecks(List<PackageLabelCheck> results, FoodSafetyPreferences preferences, FoodSafetyEvidence product)
    {
        preferences = preferences with { CeliacDisease = false };
        if (!preferences.Enabled)
            return;
        bool unknownSugar = preferences.Watch.HasFlag(IngredientWatch.HighFructoseCornSyrup) && product.AddedSugars is null;
        if (unknownSugar)
            preferences = preferences with { Watch = preferences.Watch & ~IngredientWatch.HighFructoseCornSyrup };
        var assessment = FoodSafety.Assess(preferences, product, includeUnreportedAddedSugar: false);
        foreach (var alert in assessment.Alerts)
            results.Add(new("Food safety", alert.Title, $"{alert.Evidence} {alert.Explanation}", alert.Reference,
                UsesLabel: alert.Evidence.StartsWith("Ingredient list", StringComparison.Ordinal), IsAlert: true));
        if (assessment.IngredientListUnavailable)
            results.Add(new("Food safety", "Ingredient list unavailable",
                "Use the current package to check your ingredient watch list and additive options.", null));
        if (unknownSugar)
            results.Add(new("Food safety", "Added sugars unavailable", "The corn syrup watch needs a reported added-sugars value.", null));
        if ((preferences.AlcoholicBeverages || preferences.ProcessedMeat) && product.Category is null && !product.IsGeneric)
            results.Add(new("Food safety", "Catalog category unavailable", "Alcoholic beverage and processed meat checks use catalog category evidence.",
                null, UsesLabel: false));
    }

    internal static PackageLabelReview Create(LabelCheckSettings settings, NutritionDetails details,
        ProductSource? productSource = null)
    {
        string? ingredients = NutritionDetails.NormalizeIngredients(details.Ingredients);
        productSource ??= details.ProductSource?.Source;
        string? source = ingredients is null ? null : productSource is ProductSource provider
            ? ProductProvenance.Describe(provider) : "Recorded package label";
        var evidence = new FoodHealthEvidence(ingredients) { FromUserLabel = productSource == ProductSource.MyLabels };
        var checks = new List<PackageLabelCheck>(2);
        if (settings.Allergens != FoodAllergens.None)
        {
            // The shared rules keep a declared match separate from an advisory match.
            var profile = new HealthProfile { Allergens = settings.Allergens };
            var portion = new HealthNutrition(null, null, null, null, null, null, null, null) { Evidence = evidence };
            var result = HealthAdvisor.CheckPortion(profile, null, portion, "", personalTrigger: false).Single();
            checks.Add(new PackageLabelCheck("Allergens",
                ingredients is null ? "Ingredient list unavailable" : result.Label,
                result.Status == PortionHealthStatus.Unknown
                    ? "Review the ingredients and allergen statements for your selected allergens."
                    : result.Reason,
                HealthAdvisor.AllergySource, IsAlert: result.Status is PortionHealthStatus.LabelWarning or PortionHealthStatus.Review));
        }

        if (settings.Gluten)
        {
            var result = FoodSafety.CheckGlutenLabel(evidence);
            checks.Add(result is null
                ? new PackageLabelCheck("Gluten", ingredients is null ? "Ingredient list unavailable" : "Verify current label",
                    "Check the current package for gluten information and any cross-contact statements.", FoodSafety.CeliacSource)
                : new PackageLabelCheck("Gluten", result.Title, $"{result.Evidence} {result.Explanation}", result.Reference, IsAlert: true));
        }

        return new PackageLabelReview(ingredients, source, checks);
    }
}
