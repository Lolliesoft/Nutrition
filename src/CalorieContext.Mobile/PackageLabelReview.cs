using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record PackageLabelCheck(string Name, string Summary, string Reason, HealthReference Reference);

internal sealed record PackageLabelReview(string? Ingredients, string? Source, IReadOnlyList<PackageLabelCheck> Checks)
{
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
                HealthAdvisor.AllergySource));
        }

        if (settings.Gluten)
        {
            var result = FoodSafety.CheckGlutenLabel(evidence);
            checks.Add(result is null
                ? new PackageLabelCheck("Gluten", ingredients is null ? "Ingredient list unavailable" : "Verify current label",
                    "Check the current package for gluten information and any cross-contact statements.", FoodSafety.CeliacSource)
                : new PackageLabelCheck("Gluten", result.Title, $"{result.Evidence} {result.Explanation}", result.Reference));
        }

        return new PackageLabelReview(ingredients, source, checks);
    }
}
