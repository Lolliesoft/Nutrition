using System.Text.Json;
using CalorieContext.Core;

static void Check(bool passed, string name)
{
    if (!passed) throw new Exception(name);
    Console.WriteLine($"PASS: {name}");
}

var nutrition = new HealthNutrition(200, 5, 600, 10, null, 2, 8, 12)
{
    Carbohydrates = 48,
    Cholesterol = 0
};
var original = new HealthProfile(true, true, true, StoneType.Unknown, 2300, 20, 1000);
var originalNotes = HealthAdvisor.Evaluate(original, nutrition);
Check(HealthAdvisor.Evaluate(new(), nutrition).Count == 0, "opt-in only");
Check(originalNotes.Any(note => note.Level == "Review portion" && note.Message.Contains("Sodium")), "portion budget warning");
Check(originalNotes.Any(note => note.Message.Contains("Dietary calcium: unknown")), "unknown calcium");
Check(originalNotes.Any(note => note.Message.Contains("Stone type unknown")), "unknown stone type");
Check(!HealthAdvisor.Evaluate(original, nutrition, daily: true).Any(note => note.Level == "Review portion"), "no portion flag on daily totals");
Check(HealthAdvisor.Evaluate(original, nutrition with { Sodium = 2500 }, daily: true).Any(note => note.Level == "Over budget"), "over budget");
Check(HealthAdvisor.Evaluate(original, nutrition with { Sodium = null }).Any(note => note.Level == "Unknown"), "unknown sodium");
Check(HealthAdvisor.Evaluate(original with { Stone = StoneType.UricAcid }, nutrition).Any(note => note.Message.Contains("Purine values are unavailable")), "uric acid guidance explains unavailable purines");
Check(!HealthAdvisor.Evaluate(original, nutrition, foodName: "Almonds").Any(note => note.Level == "Review ingredients"), "no oxalate flag when stone type is unknown");
Check(HealthAdvisor.Evaluate(original with { Stone = StoneType.CalciumOxalate }, nutrition, foodName: "Almonds").Any(note => note.Level == "Review ingredients"), "conditional ingredient review");
Check(HealthAdvisor.Evaluate(original with { Stone = StoneType.CalciumPhosphate }, nutrition).Any(note => note.Message.Contains("calcium phosphate stone plan")), "calcium phosphate guidance");
Check(HealthAdvisor.Evaluate(original with { Stone = StoneType.Cystine }, nutrition).Any(note => note.Message.Contains("cystine stone prevention")), "cystine guidance");

const string legacyJson = """
    {"Liver":true,"Stones":true,"Digestive":false,"Stone":3,"SodiumBudget":1800,"SaturatedFatBudget":18,"CalciumTarget":950,"Enabled":true}
    """;
var legacy = JsonSerializer.Deserialize<HealthProfile>(legacyJson)!;
Check(legacy is { Liver: true, Stones: true, Digestive: false, Stone: StoneType.CalciumPhosphate,
    SodiumBudget: 1800, SaturatedFatBudget: 18, CalciumTarget: 950, Cardiovascular: false, Diabetes: false,
    CarbohydrateBudget: null }, "legacy profile fields and stone value survive with new profiles off");

var diabetes = new HealthProfile { Diabetes = true, CarbohydrateBudget = 120 };
Check(JsonSerializer.Deserialize<HealthProfile>(JsonSerializer.Serialize(diabetes)) == diabetes, "new profile settings round-trip");
var diabetesNotes = HealthAdvisor.Evaluate(diabetes, nutrition);
Check(diabetes.Enabled && diabetesNotes.Any(note => note.Topic == "Diabetes" &&
    note.References.Any(source => source.Url.Contains("cdc.gov")) && note.References.Any(source => source.Url.Contains("diabetes.org"))),
    "diabetes can opt in alone and cites both meal planning and carb counting guidance");
Check(diabetesNotes.Any(note => note.Message.StartsWith("Total carbohydrate: 48 g") && note.Level == "Information"), "carb comparison uses total carbohydrate and avoids the portion heuristic");
Check(diabetesNotes.Any(note => note.Message.StartsWith("Total sugar: 10 g")), "total sugar displayed separately");
Check(HealthAdvisor.Evaluate(diabetes, nutrition with { Carbohydrates = 125 }, daily: true)
    .Any(note => note is { Level: "Over budget" } && note.Message.StartsWith("Total carbohydrate: 125 g")), "daily carb budget comparison");
Check(HealthAdvisor.Evaluate(diabetes, nutrition with { Carbohydrates = null }, daily: true)
    .Any(note => note is { Level: "Unknown" } && note.Message.StartsWith("Total carbohydrate: unknown")), "unknown carb total has no budget comparison");

var heart = new HealthProfile { Cardiovascular = true };
var heartNotes = HealthAdvisor.Evaluate(heart, nutrition);
Check(heart.Enabled && heartNotes.Any(note => note.Topic == "Cardiovascular health" && note.References.Count == 2), "cardiovascular opt-in and sources");
Check(heartNotes.Any(note => note.Message.StartsWith("Dietary cholesterol: 0 mg")), "zero dietary cholesterol is a recorded amount");

var multiple = original with { Cardiovascular = true, Diabetes = true, Stone = StoneType.CalciumOxalate };
static bool TradeOff(HealthNote note) => note.Topic == "Potential dietary trade-offs";
var day = HealthAdvisor.Evaluate(multiple, nutrition, daily: true);
Check(day.Count(TradeOff) == 3 && day.Where(TradeOff).All(note => note.References.Count >= 2), "daily multi-condition trade-offs and sources");
Check(day.Count(note => note.Message.StartsWith("Saturated fat:")) == 1 && day.Count(note => note.Message.StartsWith("Sodium:")) == 1,
    "shared targets appear once");
Check(HealthAdvisor.Evaluate(multiple, nutrition, foodName: "Almond butter").Where(TradeOff).Select(note => note.Level)
    .SequenceEqual(["Nuts and oxalate"]), "nut portion shows only its relevant trade-off");
Check(HealthAdvisor.Evaluate(multiple, nutrition, foodName: "Baby spinach").Where(TradeOff).Select(note => note.Level)
    .SequenceEqual(["Spinach and oxalate"]), "spinach portion shows only its relevant trade-off");
Check(!HealthAdvisor.Evaluate(multiple, nutrition, foodName: "Plain yoghurt").Any(TradeOff), "ordinary portions have no unrelated trade-offs");
Check(!HealthAdvisor.Evaluate(multiple with { Stones = false }, nutrition, foodName: "Almonds").Any(TradeOff), "disabled conditions do not produce a trade-off");
Check(!HealthAdvisor.Evaluate(multiple with { Stone = StoneType.Unknown }, nutrition, foodName: "Baby spinach").Any(TradeOff), "unknown stone type does not trigger an oxalate trade-off");
Check(!HealthAdvisor.Evaluate(diabetes, nutrition, daily: true).Any(TradeOff), "one condition has no cross-condition notice");
var emptyDay = HealthAdvisor.Evaluate(multiple, nutrition: null, daily: true);
Check(emptyDay.Any(TradeOff) && emptyDay.All(note => note.Topic != "Recorded nutrients"), "an empty day shows educational guidance without reporting amounts");

var sodiumProfile = new HealthProfile(Stones: true, Stone: StoneType.CalciumPhosphate, SodiumBudget: 2000);
var logged = nutrition with { Sodium = 1700, SaturatedFat = 14, Carbohydrates = 96 };
var oneServing = nutrition with { Sodium = 500, SaturatedFat = 1, Carbohydrates = 34 };
PortionHealthCheck SodiumCheck(double? amount, HealthNutrition? intake = null) => HealthAdvisor.CheckPortion(
    sodiumProfile, intake ?? logged, oneServing with { Sodium = amount }, "Plain crackers", personalTrigger: false).Single();

Check(SodiumCheck(500) is { Status: PortionHealthStatus.OverTarget } red && red.Reason.Contains("200 mg over"),
    "a full serving goes over the remaining sodium target");
Check(SodiumCheck(250) is { Status: PortionHealthStatus.Review } amber && amber.Reason.Contains("50 mg left"),
    "half a serving uses at least 80 percent of the remaining target");
Check(SodiumCheck(125) is { Status: PortionHealthStatus.WithinTarget } green && green.Reason.Contains("175 mg left"),
    "a quarter serving fits the remaining sodium target");
Check(SodiumCheck(240).Status == PortionHealthStatus.Review && SodiumCheck(239).Status == PortionHealthStatus.WithinTarget,
    "the portion review threshold uses the remaining amount");
Check(SodiumCheck(300).Status == PortionHealthStatus.Review && SodiumCheck(301).Status == PortionHealthStatus.OverTarget,
    "an exact daily target is distinct from exceeding it");
Check(SodiumCheck(0, logged with { Sodium = 2100 }) is { Status: PortionHealthStatus.Review } zero && zero.Reason.Contains("100 mg over already"),
    "a known zero leaves an already-over target unchanged");
Check(SodiumCheck(null) is { Status: PortionHealthStatus.Unknown } missing && missing.Reason.Contains("for this food"),
    "a missing food value is unknown");
Check(SodiumCheck(125, logged with { Sodium = null }) is { Status: PortionHealthStatus.Unknown } incomplete && incomplete.Reason.Contains("Some diary entries lack this value"),
    "a missing historical value keeps the day comparison unknown");
Check(HealthAdvisor.CheckPortion(sodiumProfile with { SodiumBudget = null }, logged, oneServing, "Plain crackers", false)
    .Single() is { Status: PortionHealthStatus.Unknown } noBudget && noBudget.Reason.Contains("target unset"),
    "a missing target does not create a default limit");

var confirmed = sodiumProfile with { Stone = StoneType.CalciumOxalate, Cardiovascular = true, SaturatedFatBudget = 18 };
var knownLowSodium = oneServing with { Sodium = 125 };
var checks = HealthAdvisor.CheckPortion(confirmed, logged, knownLowSodium, "Plain crackers", false);
Check(checks.Single(check => check.Condition == "Kidney stones") is { Status: PortionHealthStatus.Unknown, Label: "Oxalate unknown" } stone
    && stone.Reason.Contains("175 mg left"), "confirmed calcium oxalate shows the sodium comparison and unknown oxalate");
Check(checks.Single(check => check.Condition == "Cardiovascular health") is { Status: PortionHealthStatus.WithinTarget } heartCheck
    && heartCheck.Calculations.Count == 2, "cardiovascular review includes both targets");
var ingredient = HealthAdvisor.CheckPortion(confirmed, logged, knownLowSodium, "Baby spinach", false).First();
Check(ingredient is { Status: PortionHealthStatus.Review, Label: "Review ingredient" } && ingredient.Reason.Contains("mentions spinach")
    && ingredient.Guidance.SelectMany(note => note.References).Any(source => source.Url == HealthAdvisor.StoneSource),
    "a name match is a review cue for confirmed calcium oxalate and includes its source");
Check(HealthAdvisor.CheckPortion(confirmed with { Stone = StoneType.Unknown }, logged, knownLowSodium, "Baby spinach", false).First()
    is { Status: PortionHealthStatus.Unknown, Label: "Stone type unknown" }, "an unknown stone type does not flag a named ingredient");
Check(HealthAdvisor.CheckPortion(confirmed, logged, oneServing, "Baby spinach", false).First().Status == PortionHealthStatus.OverTarget,
    "a documented budget overage takes precedence over the ingredient review");
Check(HealthAdvisor.CheckPortion(confirmed, logged with { SaturatedFat = null }, oneServing, "Plain crackers", false).Last()
    is { Status: PortionHealthStatus.OverTarget, Label: "Over sodium target" }, "a known overage still appears when another heart target is unknown");

Check(HealthAdvisor.CheckPortion(new HealthProfile(Liver: true, SaturatedFatBudget: 18), logged, oneServing, "Plain crackers", false)
    .Single() is { Status: PortionHealthStatus.WithinTarget } liver && liver.Reason.Contains("Added sugar unknown"),
    "fatty liver names the known check and missing added sugar");
Check(HealthAdvisor.CheckPortion(diabetes, logged, oneServing, "Plain crackers", false).Single()
    is { Status: PortionHealthStatus.OverTarget } carb && carb.Reason.Contains("10 g over"), "total carbs use the selected diary day's logged amount");
Check(HealthAdvisor.CheckPortion(diabetes with { CarbohydrateBudget = 0.3 }, logged with { Carbohydrates = 0.1 },
    oneServing with { Carbohydrates = 0.2 }, "Plain crackers", false).Single() is { Status: PortionHealthStatus.Review },
    "decimal rounding at the target does not show an overage");
Check(HealthAdvisor.CheckPortion(new HealthProfile(Digestive: true), logged, oneServing, "Plain crackers", true).Single()
    is { AllowsTriggerMark: true, Status: PortionHealthStatus.Review, Label: "Personal trigger" }, "a personally marked food gets a digestive review cue");
Check(HealthAdvisor.CheckPortion(new HealthProfile(Digestive: true), logged, oneServing, "Plain crackers", false).Single()
    is { Status: PortionHealthStatus.Unknown }, "unrecorded personal tolerance is unknown");
Check(HealthAdvisor.CheckPortion(new(), logged, oneServing, "Plain crackers", true).Count == 0, "Add Food checks respect condition opt-in");

var labelLimits = nutrition with { Sodium = 460, SaturatedFat = 4, AddedSugars = 10 };
Check(HealthAdvisor.ServingWarnings(labelLimits).Count == 3, "FDA warnings include the exact 20 percent threshold for all three nutrients");
Check(HealthAdvisor.ServingWarnings(labelLimits with { Sodium = 459.99, SaturatedFat = 3.99, AddedSugars = 9.99 }).Count == 0,
    "FDA warning uses the unrounded serving amount");
Check(!HealthAdvisor.ServingWarnings(nutrition with { Sugar = 39, AddedSugars = null }).Any(warning => warning.Nutrient == "added sugar"),
    "total sugar does not supply an added-sugar value");

var cola = new HealthNutrition(140, 0, 45, 39, 0, 0, 0, 0)
{
    Carbohydrates = 39, AddedSugars = 39,
    Evidence = new(Ingredients: "Carbonated water, high fructose corn syrup, caffeine")
};
Check(HealthAdvisor.ServingWarnings(cola).Single() is { Nutrient: "added sugar", DailyValueFraction: .78 } &&
    HealthAdvisor.CheckPortion(diabetes, logged with { Carbohydrates = 0 }, cola, "Cola", false).Single().Status == PortionHealthStatus.WithinTarget,
    "a verified high added-sugar portion can fit the carb target at the same time");
Check(HealthAdvisor.ServingWarnings(cola with { AddedSugars = 9.75 }).Count == 0,
    "a quarter label serving falls below the added sugar warning threshold");

var conditions = new HealthProfile(SodiumBudget: 2000) { HighBloodPressure = true, Reflux = true, LactoseIntolerance = true };
Check(JsonSerializer.Deserialize<HealthProfile>(JsonSerializer.Serialize(conditions)) == conditions,
    "all new conditions persist in the health profile");
var optionChecks = HealthAdvisor.CheckPortion(conditions, logged, cola, "Cola", false);
Check(optionChecks.Count == 3 && optionChecks.Single(check => check.Condition == "High blood pressure").Reason.Contains("255 mg left"),
    "blood pressure uses the personal sodium target");
Check(optionChecks.Single(check => check.Condition == "Acid reflux (GERD)") is { Status: PortionHealthStatus.Review } reflux &&
    reflux.Reason.Contains("caffeine"), "reflux uses a reported ingredient cue");
Check(optionChecks.Single(check => check.Condition == "Lactose intolerance").Status == PortionHealthStatus.Unknown,
    "unlisted lactose leaves tolerance unknown");
Check(HealthAdvisor.CheckPortion(new HealthProfile { LactoseIntolerance = true }, logged,
    cola with { Evidence = new("Oat milk, sunflower oil") }, "Oat drink", false).Single().Status == PortionHealthStatus.Unknown,
    "plant milk does not trigger the dairy ingredient rule");
Check(HealthAdvisor.CheckPortion(new HealthProfile { LactoseIntolerance = true }, logged,
    cola with { Evidence = new("Sugar, skim milk, cocoa") }, "Dessert", false).Single() is { Status: PortionHealthStatus.Review, AllowsTriggerMark: true },
    "a milk ingredient prompts a review and offers problem marking");
Check(HealthAdvisor.CheckPortion(new HealthProfile { Reflux = true }, logged, nutrition, "Unlabelled food", true).Single()
    is { Status: PortionHealthStatus.Unknown, Label: "Tolerance unknown" }, "a general problem mark does not imply a specific ailment trigger");

var labelSpinach = knownLowSodium with { Evidence = new("Flour, water, spinach") };
Check(HealthAdvisor.CheckPortion(confirmed, logged, labelSpinach, "Pasta", false).First()
    is { Status: PortionHealthStatus.Review } listed && listed.Reason.Contains("Ingredient list mentions spinach") && listed.Reason.Contains("Oxalate unknown"),
    "verified ingredient mentions can flag a mixed food without inventing milligrams");
var measurement = new HealthReference("Oxalate study", "https://doi.org/10.1006/jfca.2000.0879");
var spinachPortion = knownLowSodium with { Oxalate = 154.8, Evidence = new(OxalateSource: measurement) };
var oxalateCheck = HealthAdvisor.CheckPortion(confirmed, logged, spinachPortion, "Spinach", false).First();
Check(oxalateCheck.Reason.Contains("Estimated oxalate") && oxalateCheck.Guidance.SelectMany(note => note.References).Contains(measurement),
    "a known oxalate estimate shows its measurement source");

var foodSafety = new FoodSafetyPreferences(AlcoholicBeverages: true, ProcessedMeat: true, FdaAdditiveNotices: true,
    Watch: IngredientWatch.Red40 | IngredientWatch.HighFructoseCornSyrup | IngredientWatch.Aspartame);
var labelledProduct = new FoodSafetyEvidence("Fruit soda", "USDA FoodData Central", "Branded foods / Soda",
    "United States", "2026-10-29", new("Carbonated water, high-fructose corn syrup, FD&C Red No. 40, aspartame")) { AddedSugars = 6 };
Check(!legacy.FoodSafety.Enabled && !new HealthProfile().HasFoodGuidance, "existing profiles start with food safety alerts off");
var safetyOnly = new HealthProfile { FoodSafety = foodSafety };
Check(safetyOnly.HasFoodGuidance && !safetyOnly.Enabled && JsonSerializer.Deserialize<HealthProfile>(JsonSerializer.Serialize(safetyOnly)) == safetyOnly,
    "food alert choices persist independently of condition goals");
Check(FoodSafety.Assess(default, labelledProduct).Alerts.Count == 0, "food safety preferences remain opt-in when added sugars are reported");

var missingAddedSugar = labelledProduct with { AddedSugars = null };
var automaticSugarCue = FoodSafety.Assess(default, missingAddedSugar);
Check(automaticSugarCue.Alerts.Single() is { Review: true,
    Title: "High-fructose corn syrup listed · Added sugar amount unknown" } cue &&
    cue.Evidence.Contains("high-fructose corn syrup") && cue.Explanation.Contains("10 g per serving"),
    "directly listed high-fructose corn syrup with missing added sugars gets an automatic review cue");
Check(FoodSafety.Assess(foodSafety, missingAddedSugar).Alerts.Count(alert => alert.Title.StartsWith("High-fructose corn syrup listed")) == 1,
    "the watch list and automatic sugar cue display a single match");
Check(FoodSafety.Assess(default, labelledProduct with { AddedSugars = 0 }).Alerts.Count == 0,
    "a reported zero is treated as a known added sugar amount");
Check(FoodSafety.Assess(default, missingAddedSugar with { Label = new("Water, HFCS-free. May contain high fructose corn syrup.") }).Alerts.Count == 0 &&
    FoodSafety.Assess(default, missingAddedSugar with { Label = new("Fructose, water") }).Alerts.Count == 0 &&
    FoodSafety.Assess(default, missingAddedSugar with { Label = new("HFCS", FromCatalogIdentity: true) }).Alerts.Count == 0 &&
    !FoodSafety.Assess(default, missingAddedSugar with { Label = new() }).IngredientListUnavailable,
    "the automatic cue uses declared ingredient text and requires a match");

var ingredientCheck = FoodSafety.Assess(foodSafety, labelledProduct);
Check(ingredientCheck.Alerts.Count == 3 && ingredientCheck.Alerts.All(alert => !alert.Review), "three watched ingredients produce informational matches");
Check(ingredientCheck.Alerts.Single(alert => alert.Title == "Red 40 listed").Evidence.Contains("Red No. 40"), "show the matched label text");
Check(ingredientCheck.Notes().Any(note => note.Topic == "Product record" && note.Message.Contains("Catalog market United States") &&
    note.Message.Contains("Published 2026-10-29")), "why shows catalog market and publication date");

FoodSafetyAssessment Ingredients(string? text, string? market = "United States") =>
    FoodSafety.Assess(foodSafety, labelledProduct with { MarketCountry = market, Label = new(text) });
Check(Ingredients("CONTAINS 2% OR LESS OF Allura Red AC, high fructose corn syrup, E951").Alerts.Count == 3,
    "ingredient qualifiers and alternate names are recognized");
Check(Ingredients("Free from Red 40, water, Red No. 400, aspartame-free, fructose").Alerts.Count == 0,
    "free-from claims, lookalike numbers and ordinary fructose do not match");
Check(Ingredients("Water, sugar. May contain other colors, Red 40 and erythrosine.").Alerts.Count == 0,
    "advisory lists do not become declared ingredients");
Check(Ingredients("No artificial colors. Ingredients: water, E129").Alerts.Single().Title == "Red 40 listed",
    "use the ingredient section when package text has a separate claim");
Check(Ingredients(null).IngredientListUnavailable && Ingredients("N/A").IngredientListUnavailable,
    "unavailable label data stays unknown");

var usNotes = Ingredients("Sugar, E 127, BROMINATED VEGETABLE OIL");
Check(usNotes.Alerts.Count == 2 && usNotes.Alerts.All(alert => alert.Review) &&
    usNotes.Alerts.Single(alert => alert.Title.StartsWith("Red 3")).Explanation.Contains("January 15, 2027"),
    "U.S. Red 3 and BVO notices use the correct ingredient and deadline");
Check(Ingredients("Erythrosine", "Canada").Alerts.Single() is { Review: false, Title: "Red 3 listed · U.S. FDA notice" },
    "U.S. notices retain their jurisdiction on foreign product records");
Check(FoodSafety.Assess(foodSafety with { FdaAdditiveNotices = false }, labelledProduct with { Label = new("E127, BVO") }).Alerts.Count == 0,
    "the regulatory notice preference is independent of the watch list");

FoodSafetyAssessment CatalogType(string name, string category, string source = "USDA FoodData Central") =>
    FoodSafety.Assess(foodSafety, new(name, source, category, null, null, new()));
Check(CatalogType("PREMIUM LARGE BEER", "Branded foods / Beer").Alerts.Single() is { Review: true, Title: "Alcoholic beverage · cancer risk" },
    "a clearly identified branded beer gets an alcohol alert");
Check(CatalogType("India Pale Ale 9.0% ABV", "Branded foods / Beer").Alerts.Count == 1 &&
    CatalogType("Premium Beer 4,0% ABV", "Branded foods / Beer").Alerts.Count == 1,
    "a nonzero alcohol percentage with a decimal zero still gets an alcohol alert");
Check(CatalogType("Cabernet Sauvignon", "Wines", "Legacy 2007").Alerts.Single().Reference.Url.Contains("cancer.gov"),
    "a bottle of wine in the legacy catalog gets sourced alcohol guidance");
Check(CatalogType("Ginger beer mixer", "Branded foods / Beer").Alerts.Count == 0 &&
    CatalogType("Aperitif 0%", "Branded foods / Alcoholic Beverages").Alerts.Count == 0 &&
    CatalogType("Heineken 0.0", "Branded foods / Beer").Alerts.Count == 0 &&
    CatalogType("Bourbon sauce", "Branded foods / Alcohol").Alerts.Count == 0, "mixers, zero-alcohol drinks and sauces stay unflagged");
Check(CatalogType("Applewood smoked bacon", "Branded foods / Bacon, Sausages & Ribs").Alerts.Single()
    is { Review: true, Title: "Processed meat · colorectal cancer risk" }, "a clearly identified meat product gets the colorectal risk alert");
Check(CatalogType("Plant‑based beef jerky", "Branded foods / Bacon").Alerts.Count == 0 &&
    CatalogType("Shiitake bacon", "Branded foods / Bacon").Alerts.Count == 0 &&
    CatalogType("Pork, fresh, leg (ham), raw", "SR Legacy / Pork Products").Alerts.Count == 0 &&
    CatalogType("Fresh ground pork sausage", "Branded foods / Sausages, Hotdogs & Brats").Alerts.Count == 0 &&
    CatalogType("Bacon-flavored chips", "Branded foods / Bacon").Alerts.Count == 0,
    "plant alternatives, fresh meats and meat-flavored snacks stay unflagged");

var dietary = new FoodSafetyPreferences { CeliacDisease = true, CaffeineSleep = true, PartiallyHydrogenatedOils = true };
var dietaryProfile = new HealthProfile { FoodSafety = dietary };
Check(dietaryProfile.HasFoodGuidance && !dietaryProfile.Enabled &&
    JsonSerializer.Deserialize<HealthProfile>(JsonSerializer.Serialize(dietaryProfile)) == dietaryProfile,
    "dietary alert preferences persist independently of daily condition targets");

FoodSafetyAssessment DietaryLabel(string? label, FoodSafetyPreferences? preferences = null, string name = "Example product") =>
    FoodSafety.Assess(preferences ?? dietary, labelledProduct with { ProductName = name, Label = new(label) });

Check(DietaryLabel("Wheat flour, caffeine, partially hydrogenated soybean oil", default(FoodSafetyPreferences)).Alerts.Count == 0,
    "new dietary and ingredient checks require opt-in");
Check(DietaryLabel("No artificial colors. Ingredients: whole Wheat flour, water, barley malt").Alerts.Single()
    is { Review: true, Title: "Celiac disease · Gluten source listed" } gluten && gluten.Evidence.Contains("Wheat"),
    "declared gluten sources show the matched list text");
Check(DietaryLabel("Rice flour. Contains: WHEAT.").Alerts.Single().Title == "Celiac disease · Gluten source listed" &&
    DietaryLabel("Salt, rye flour").Alerts.Single().Title == "Celiac disease · Gluten source listed" &&
    DietaryLabel("Whole spelt, water").Alerts.Single().Title == "Celiac disease · Gluten source listed",
    "wheat declarations, rye and spelt trigger celiac guidance");
Check(DietaryLabel("Cocoa, sugar. May contain wheat and barley.").Alerts.Single()
    is { Title: "Celiac disease · Possible gluten cross-contact", Review: true } &&
    DietaryLabel("Rice flour. Made on shared equipment with rye.").Alerts.Single().Title.Contains("cross-contact"),
    "the celiac check preserves advisory evidence without confusing it with declared ingredients");
Check(DietaryLabel("Oatmeal, salt").Alerts.Single().Title.Contains("Check oats") &&
    DietaryLabel("Water, malt extract").Alerts.Single().Title.Contains("Verify malt source"),
    "oats and unspecified malt receive their own package checks");
Check(DietaryLabel("Gluten-free. Ingredients: rice flour, processed wheat starch*. Contains wheat*. *Wheat has been processed to meet gluten-free requirements.")
    .Alerts.Single().Title == "Celiac disease · Verify wheat starch" &&
    DietaryLabel("Wheat starch, barley").Alerts.Single().Title == "Celiac disease · Gluten source listed",
    "wheat starch review respects separately listed gluten grains and points to the gluten-free claim");
Check(DietaryLabel("Buckwheat flour, brown rice malt syrup, maltodextrin. No wheat or barley.").Alerts.Count == 0 &&
    DietaryLabel(null, name: "Wheat bread").IngredientListUnavailable,
    "lookalikes and free-from claims do not create matches, and missing labels stay unknown");

Check(DietaryLabel("Water, CAFFEINE ANHYDROUS").Alerts.Single() is { Review: true, Title: "Caffeine source · Sleep" } caffeine &&
    caffeine.Evidence.Contains("CAFFEINE ANHYDROUS") && caffeine.Explanation.Contains("amount in this portion is unknown") &&
    DietaryLabel("Water, guaraná seed extract").Alerts.Single().Title == "Caffeine source · Sleep",
    "sleep guidance shows declared caffeine and guarana with an unknown dose");
Check(DietaryLabel("Caffeine-free. Ingredients: Water, flavoring. May contain caffeine.").Alerts.Count == 0 &&
    DietaryLabel("Water, chamomile", name: "Herbal energy tea").Alerts.Count == 0,
    "sleep alerts skip free-from and advisory-only matches and names alone");
Check(FoodSafety.Assess(dietary with { CeliacDisease = false, PartiallyHydrogenatedOils = false },
    labelledProduct with { Label = new("coffee", FromCatalogIdentity: true) }).Alerts.Single().Evidence.Contains("regular brewed coffee"),
    "sleep guidance recognizes a verified brewed coffee record");

Check(DietaryLabel("Water, PARTIALLY HYDROGENATED SOYBEAN AND COTTONSEED OIL").Alerts.Single()
    is { Review: true, Title: "Partially hydrogenated oil listed" } partial && partial.Evidence.Contains("COTTONSEED OIL") &&
    DietaryLabel("Vegetable oil (high oleic soybean and/or partially hydrogenated cottonseed)").Alerts.Count == 1,
    "the trans fat source rule matches direct and parenthetical oil declarations");
Check(DietaryLabel("oil, fully hydrogenated palm oil, hydrogenated soybean oil").Alerts.Count == 0 &&
    DietaryLabel("oil, no partially hydrogenated oils").Alerts.Count == 0,
    "generic and fully hydrogenated oils and free-from statements do not match the partial oil rule");

var care = new HealthProfile
{
    Diabetes = true, DiabetesType = DiabetesKind.Type1, MealCarbohydrateBudget = 45,
    Hyperlipidemia = true, Gout = true, Ibs = true, Ibd = true, ChronicKidneyDisease = true, KidneyProteinBudget = 50,
    Allergens = FoodAllergens.Peanut | FoodAllergens.Sesame, Dysphagia = true, IddsiFoodLevel = 6, IddsiDrinkLevel = 0,
    SwallowingInstructions = "Use prescribed preparation", Pku = true
};
Check(JsonSerializer.Deserialize<HealthProfile>(JsonSerializer.Serialize(care)) == care && care.UsesProblemFoods &&
    !legacy.Ibs && legacy.Allergens == FoodAllergens.None && legacy.DiabetesType == DiabetesKind.Unspecified,
    "care plans round-trip and older profiles keep the new checks off");

var coreMeal = diabetes with { DiabetesType = DiabetesKind.Type2, CarbohydrateBudget = 200, MealCarbohydrateBudget = 45 };
var mealPortion = nutrition with { Carbohydrates = 20 };
var mealLogged = logged with { Carbohydrates = 60 };
var mealOver = HealthAdvisor.CheckPortion(coreMeal, mealLogged, mealPortion, "Lunch food", false, meal: new("Lunch", 30)).Single();
Check(mealOver.Status == PortionHealthStatus.OverTarget && mealOver.Label == "Over meal carb target" &&
    mealOver.Calculations.Any(line => line.Contains("Lunch meal target")) && mealOver.Calculations.Any(line => line.Contains("daily target")),
    "meal comparison uses the selected meal and competes independently with the day target");
Check(HealthAdvisor.CheckPortion(coreMeal, mealLogged, mealPortion, "Snack food", false, meal: new("Snack", 0)).Single().Status == PortionHealthStatus.WithinTarget &&
    HealthAdvisor.CheckPortion(coreMeal with { CarbohydrateBudget = null }, mealLogged, mealPortion, "Snack food", false, meal: new("Snack", null)).Single().Status == PortionHealthStatus.Unknown,
    "empty meal totals and missing meal amounts are distinct");
Check(HealthAdvisor.Evaluate(coreMeal, nutrition).Any(note => note.Message.Contains("Type 2 diabetes") && note.Message.Contains("measured glycemic index")) &&
    HealthAdvisor.Evaluate(coreMeal with { DiabetesType = DiabetesKind.Prediabetes }, nutrition).Any(note => note.Message.StartsWith("Prediabetes")),
    "type-sensitive diabetes guidance explains what glycemic load needs");

PortionHealthCheck CareCheck(HealthProfile profile, string? label, bool trigger = false, string name = "Example food",
    FoodSafetyEvidence? product = null, HealthNutrition? amount = null) =>
    HealthAdvisor.CheckPortion(profile, logged, (amount ?? nutrition) with { Evidence = new(label) }, name, trigger, product).Single();

Check(CareCheck(new(Liver: true), "Water, high-fructose corn syrup") is { Status: PortionHealthStatus.Review, Label: "Review added-sugar source" },
    "MASLD sees verified high-fructose corn syrup without inventing sugar grams");
Check(CareCheck(new() { Hyperlipidemia = true }, "Partially hydrogenated soybean oil") is
    { Status: PortionHealthStatus.Review, Label: "Industrial trans fat source" }, "hyperlipidemia sees declared industrial trans fat sources");

var withGout = new HealthProfile { Gout = true };
var lager = labelledProduct with { ProductName = "Premium lager", Category = "Beer" };
Check(CareCheck(withGout, "Water", product: lager).Label == "Review alcohol" &&
    CareCheck(withGout, "Water", product: lager with { ProductName = "Ginger beer mixer" }).Status == PortionHealthStatus.Unknown &&
    CareCheck(withGout, "Chicken liver, sea salt").Label == "Review purine source" &&
    CareCheck(withGout, "Kidney beans, anchovy oil").Status == PortionHealthStatus.Unknown &&
    CareCheck(withGout, "Water, HFCS").Label == "Review added-sugar source",
    "gout flags evidence of selected purine sources, alcoholic drinks and HFCS without guessing from mixers or kidney beans");
Check(CareCheck(withGout, null, name: "Fish, sardines, canned in water", product: labelledProduct with { IsGeneric = true }).Label == "Review purine source",
    "the gout check recognizes a specific generic sardine entry");
Check(CareCheck(withGout, null, name: "Offal: Lamb, Liver, braised", product: labelledProduct with { IsGeneric = true, Category = "Offal" }).Label == "Review purine source" &&
    CareCheck(withGout, null, name: "Vegetables: Beans, kidney, raw", product: labelledProduct with { IsGeneric = true, Category = "Vegetables" }).Status == PortionHealthStatus.Unknown,
    "an exact organ-meat category catches legacy records without flagging beans");

Check(CareCheck(new() { Ibs = true }, "Onion powder, inulin") is { AllowsTriggerMark: true, Label: "Review FODMAP ingredient" } &&
    CareCheck(new() { Ibs = true }, "Garlic-infused oil, salt").Status == PortionHealthStatus.Unknown &&
    CareCheck(new() { Ibd = true }, "Onion powder, inulin").Status == PortionHealthStatus.Unknown &&
    CareCheck(new() { Ibd = true }, null, true) is { AllowsTriggerMark: true, Label: "Personal problem food" },
    "IBS label cues and IBD personal tolerance remain distinct");
Check(CareCheck(new() { Reflux = true }, "Lemon juice, cayenne").Status == PortionHealthStatus.Review &&
    CareCheck(new() { Reflux = true }, "Water, citric acid. May contain caffeine.").Status == PortionHealthStatus.Unknown,
    "GERD uses declared citrus and spice sources and skips acid names and cross-contact alone");

var kidneyPlan = new HealthProfile(SodiumBudget: 2300) { ChronicKidneyDisease = true };
var kidneyReview = CareCheck(kidneyPlan, "Reduced salt, POTASSIUM CHLORIDE, DISODIUM PHOSPHATE", amount: nutrition with { Sodium = 100 });
Check(kidneyReview.Label == "Review kidney-related additives" && kidneyReview.Reason.Contains("POTASSIUM CHLORIDE") &&
    kidneyReview.Reason.Contains("DISODIUM PHOSPHATE") && kidneyReview.Reason.Contains("potassium amount for this food is unknown") &&
    kidneyReview.Reason.Contains("phosphorus amount for this food is unknown"),
    "kidney additive matches survive a modest sodium serving and do not invent mineral quantities");
Check(CareCheck(kidneyPlan with { KidneyProteinBudget = 5 }, "Water, phosphoric acid", amount: nutrition with { Protein = 10 }).Label == "Over protein target" &&
    HealthAdvisor.Evaluate(kidneyPlan with { HighBloodPressure = true }, nutrition).Any(note => note.Message.Contains("adapting DASH")),
    "CKD keeps a prescribed protein maximum and personal potassium advice in context");

var mineralPlan = new HealthProfile { ChronicKidneyDisease = true, KidneyPotassiumBudget = 2000, KidneyPhosphorusBudget = 800 };
var potassiumSource = new NutrientSource("USDA FoodData Central · Test record", "https://fdc.nal.usda.gov/");
var mineralPortion = nutrition with { Potassium = 300, Phosphorus = 85, Sources = new(null, potassiumSource, null) };
var mineralDay = logged with { Potassium = 1850, Phosphorus = 400 };
PortionHealthCheck MineralCheck(HealthProfile profile, HealthNutrition day, HealthNutrition portion) =>
    HealthAdvisor.CheckPortion(profile, day, portion, "Test food", false).Single();
var overPotassium = MineralCheck(mineralPlan, mineralDay, mineralPortion);
Check(overPotassium is { Status: PortionHealthStatus.OverTarget, Label: "Over potassium target" } &&
    overPotassium.Calculations.Any(line => line.Contains("2150 mg")) &&
    overPotassium.Guidance.Any(note => note.References.Contains(potassiumSource.AsReference()!)),
    "CKD compares reported amounts against the prescribed daily target and shows the nutrient source");
Check(MineralCheck(mineralPlan, mineralDay with { Potassium = 1450 }, mineralPortion).Status == PortionHealthStatus.WithinTarget &&
    MineralCheck(mineralPlan, mineralDay with { Potassium = 1450, Phosphorus = 760 }, mineralPortion).Label == "Over phosphorus target" &&
    MineralCheck(mineralPlan, mineralDay with { Potassium = null }, mineralPortion).Status == PortionHealthStatus.Unknown &&
    MineralCheck(mineralPlan with { KidneyPhosphorusBudget = null }, mineralDay with { Potassium = 1450 }, mineralPortion).Status == PortionHealthStatus.Unknown,
    "CKD uses complete diary totals and needs prescribed limits for a green mineral comparison");
Check(MineralCheck(mineralPlan, mineralDay with { Potassium = 1450 }, mineralPortion with { Phosphorus = 0 }).Status == PortionHealthStatus.WithinTarget &&
    MineralCheck(mineralPlan, mineralDay with { Potassium = 1450 }, mineralPortion with { Phosphorus = null }).Label == "Phosphorus unknown" &&
    JsonSerializer.Deserialize<HealthProfile>(JsonSerializer.Serialize(mineralPlan)) == mineralPlan,
    "A reported mineral zero stays known and prescribed maxima round-trip");

var allergyPlan = new HealthProfile { Allergens = FoodAllergens.Peanut | FoodAllergens.Milk };
Check(CareCheck(allergyPlan, "Oat milk, PEANUTS. May contain milk.") is
    { Status: PortionHealthStatus.LabelWarning, HighlightInSummary: true } allergen &&
    allergen.Reason.Contains("Peanut (“PEANUTS”)") && allergen.Reason.Contains("Advisory · Milk"),
    "declared allergens and advisory-only allergens are distinguished in one red-priority check");
Check(CareCheck(allergyPlan, "Coconut milk, no peanuts. Made on shared equipment with peanuts.").Status == PortionHealthStatus.Review &&
    CareCheck(allergyPlan, "Almond milk, brown rice, coconut cream") is { Status: PortionHealthStatus.Unknown, Label: "Verify current label" } &&
    CareCheck(allergyPlan, null).Status == PortionHealthStatus.Unknown,
    "cross-contact is possible and plant milk or missing data cannot clear an allergy check");
Check(CareCheck(new() { Allergens = FoodAllergens.Milk }, "Lactose-free. Ingredients: water, sodium caseinate").Status == PortionHealthStatus.LabelWarning &&
    CareCheck(new() { Allergens = FoodAllergens.Wheat }, "Gluten-free wheat starch").Status == PortionHealthStatus.LabelWarning,
    "lactose-free and gluten-free claims are separate from protein allergies");
foreach (var (flag, label) in new[]
{
    (FoodAllergens.Egg, "egg whites"), (FoodAllergens.Fish, "salmon"), (FoodAllergens.Crustaceans, "shrimp"),
    (FoodAllergens.TreeNuts, "pistachios"), (FoodAllergens.Soy, "soy lecithin"), (FoodAllergens.Sesame, "tahini")
})
    Check(CareCheck(new() { Allergens = flag }, label).Status == PortionHealthStatus.LabelWarning, $"allergen label check recognizes {label}");

Check(CareCheck(new() { Dysphagia = true, IddsiFoodLevel = 6, IddsiDrinkLevel = 0 }, null) is
    { Status: PortionHealthStatus.Review } texture && texture.Reason.Contains("Food level 6") && texture.Reason.Contains("Drink level 0") &&
    texture.Reason.Contains("unverified"), "prescribed IDDSI levels are displayed without classifying the food texture");
Check(CareCheck(new() { Pku = true }, "Water, E962").Status == PortionHealthStatus.LabelWarning &&
    CareCheck(new() { Pku = true }, "Phenylketonurics: contains phenylalanine").Status == PortionHealthStatus.LabelWarning &&
    CareCheck(new() { Pku = true }, "Water, aspartame-free", amount: nutrition with { Protein = 0 }).Status == PortionHealthStatus.Unknown,
    "PKU detects label evidence and does not use protein grams to infer phenylalanine");
