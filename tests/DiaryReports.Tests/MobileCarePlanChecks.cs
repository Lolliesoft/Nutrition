using CalorieContext.Core;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileCarePlanChecks
{
    internal static void Run()
    {
        var workspace = Directory.CreateTempSubdirectory("CalorieContext-care-plan-");
        try
        {
            CheckDiary(workspace.FullName);
            CheckLabels();
            Console.WriteLine("Android care plans passed for saved limits, partial diary totals, ingredient evidence, and backup restore.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            workspace.Delete(recursive: true);
        }
    }

    private static void CheckDiary(string root)
    {
        string path = Path.Combine(root, "diary.sqlite");
        var store = new DiaryStore(path);
        var original = store.ReadHealthAdvisorSettings();
        Require(original == default, "A diary with no saved preferences starts with care and label checks off.");

        var day = new DateOnly(2026, 12, 6);
        var settings = original with
        {
            Kidney = new KidneyCarePlan(true, 500, 700, 55),
            Labels = new LabelCheckSettings(FoodAllergens.Milk, Gluten: true)
        };
        store.SaveHealthAdvisorEdits(original, settings);
        Require(new DiaryStore(path).ReadHealthAdvisorSettings() == settings, "Both new preferences survive reopening.");

        var guide = store.ReadProfileSettings();
        var withAllergens = settings with { Labels = new LabelCheckSettings(FoodAllergens.Milk | FoodAllergens.Peanut, Gluten: true) };
        store.SaveHealthAdvisorEdits(settings, withAllergens);
        store.SaveHealthAdvisorEdits(settings, settings with { Kidney = settings.Kidney with { PhosphorusMaximum = 800 } });
        store.SaveProfileSettings(guide, guide with
        {
            Advisor = guide.Advisor with { Sodium = new NutrientCheckSettings(true, 1800) }
        });
        var merged = store.ReadHealthAdvisorSettings();
        Require(merged.Labels == withAllergens.Labels && merged.Kidney == (settings.Kidney with { PhosphorusMaximum = 800 })
            && merged.Sodium == new NutrientCheckSettings(true, 1800), "Editing separate sections and guided setup preserves other saved settings.");

        var package = new SavedProduct("036000291452", "Test cereal", "30 g", new Nutrition(100, 4, 15, 2)
        {
            Details = default(NutritionDetails) with
            {
                Potassium = 200, Phosphorus = 0, Ingredients = "Wheat flour. Contains milk."
            }
        });
        Require(store.SaveProduct(package, editing: false), "A package label can carry nutrients and ingredients together.");
        store.Save(new DiaryEntry(0, day, "Breakfast", "Test oats", 100, null, new Nutrition(150, 8, 22, 3)
        {
            Details = default(NutritionDetails) with { Potassium = 150, Phosphorus = 60 }
        }));
        store.Save(new DiaryEntry(0, day, "Lunch", "Test entry with missing potassium", 100, null, new Nutrition(20, 0, 4, 0)
        {
            Details = default(NutritionDetails) with { Phosphorus = 0 }
        }));
        var overview = store.ReadHealthOverview(day);
        var potassium = overview.Nutrients.Single(item => item.Goal.Nutrient == AdvisorNutrient.Potassium);
        var phosphorus = overview.Nutrients.Single(item => item.Goal.Nutrient == AdvisorNutrient.Phosphorus);
        var protein = overview.Nutrients.Single(item => item.Goal.Nutrient == AdvisorNutrient.Protein);
        Require(potassium is { Goal: { Reference: 500, IsLimit: true }, Logged: { KnownTotal: 150, KnownEntries: 1, EntryCount: 2 } }
            && phosphorus.Logged == new LoggedNutrient(60, 2, 2) && protein.Logged == new LoggedNutrient(8, 2, 2),
            "The selected day's kidney figures distinguish unreported potassium from measured zero.");
        var portion = package.ForDiary(day, "Dinner", 2);
        var partial = new NutrientCheck(potassium.Logged, portion.Nutrition.Details.Potassium, potassium.Goal.Reference);
        var complete = new NutrientCheck(new LoggedNutrient(150, 1, 1), 400, 500);
        Require(partial is { Projected: 550, Comparison: null }
            && complete.Comparison is { Projected: 550, Status: PortionHealthStatus.OverTarget }
            && portion.Nutrition.Details.Ingredients == package.Nutrition.Details.Ingredients,
            "Scaling a serving changes nutrients and keeps label evidence. Partial days expose only their known subtotal.");

        store.Save(portion);
        using var zip = new MemoryStream();
        store.ExportBackup(zip, root, DateTimeOffset.UnixEpoch);
        zip.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(zip, root);
        var restored = new DiaryStore(Path.Combine(root, "restored.sqlite"));
        restored.RestoreAndroidBackup(backup, root, saveRecovery: null);
        Require(restored.ReadHealthAdvisorSettings() == merged
            && restored.ReadSavedProduct(package.Barcode)?.Nutrition.Details.Ingredients == package.Nutrition.Details.Ingredients
            && restored.ReadDay(day).Single(entry => entry.Meal == "Dinner").Nutrition == portion.Nutrition,
            "Android backup and restore keep care settings, label text and the logged portion snapshot.");
    }

    private static void CheckLabels()
    {
        var settings = new LabelCheckSettings(FoodAllergens.Milk | FoodAllergens.Peanut, Gluten: true);
        var details = default(NutritionDetails) with { Ingredients = "Ingredients: wheat flour, whey. Contains milk. May contain peanuts." };
        var review = PackageLabelReview.Create(settings, details, ProductSource.MyLabels);
        var allergens = review.Checks.Single(check => check.Name == "Allergens");
        var gluten = review.Checks.Single(check => check.Name == "Gluten");
        Require(review.Source == "My labels" && allergens.IsAlert && gluten.IsAlert && allergens.Summary == "Selected allergen source listed"
            && allergens.Reason.Contains("Advisory", StringComparison.Ordinal)
            && allergens.Reason.Contains("peanuts", StringComparison.Ordinal)
            && gluten.Summary.Contains("Gluten source listed", StringComparison.Ordinal),
            "The shared label rules surface reported ingredients and distinguish a cross-contact advisory.");

        var advisory = PackageLabelReview.Create(settings, details with { Ingredients = "Corn, salt. May contain peanuts." },
            ProductSource.OpenFoodFacts);
        Require(advisory.Source == "Open Food Facts"
            && advisory.Checks.First() is { Summary: "Possible allergen cross-contact", IsAlert: true }
            && advisory.Checks.Last() is { Summary: "Verify current label", IsAlert: false },
            "An advisory and a label with no gluten term each show the appropriate review state.");

        var missing = PackageLabelReview.Create(settings, default);
        Require(missing.Checks.Count == 2 && missing.Checks.All(check => !check.IsAlert && check.Summary == "Ingredient list unavailable")
            && NutritionDetails.NormalizeIngredients(new string('x', NutritionDetails.IngredientTextLimit + 1)) is null,
            "Missing or oversized text is unavailable rather than a cleared check or a partial ingredient list.");
    }

    private static void Require(bool condition, string explanation)
    {
        if (!condition)
            throw new InvalidOperationException(explanation);
    }
}
