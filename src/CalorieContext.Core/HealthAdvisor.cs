using System.Text.RegularExpressions;

namespace CalorieContext.Core;

public enum StoneType { Unknown, CalciumOxalate, UricAcid, CalciumPhosphate, Other, Cystine }
public enum DiabetesKind { Unspecified, Type1, Type2, Prediabetes }

[Flags]
public enum FoodAllergens
{
    None = 0, Milk = 1, Egg = 2, Fish = 4, Crustaceans = 8, TreeNuts = 16, Peanut = 32,
    Wheat = 64, Soy = 128, Sesame = 256
}

public sealed record HealthProfile(bool Liver = false, bool Stones = false, bool Digestive = false,
    StoneType Stone = StoneType.Unknown, double? SodiumBudget = null, double? SaturatedFatBudget = null,
    double? CalciumTarget = null)
{
    public bool Cardiovascular { get; init; }
    public bool Diabetes { get; init; }
    public bool HighBloodPressure { get; init; }
    public bool Reflux { get; init; }
    public bool LactoseIntolerance { get; init; }
    public double? CarbohydrateBudget { get; init; }
    public FoodSafetyPreferences FoodSafety { get; init; }
    public DiabetesKind DiabetesType { get; init; }
    public double? MealCarbohydrateBudget { get; init; }
    public bool Hyperlipidemia { get; init; }
    public bool Gout { get; init; }
    public bool Ibs { get; init; }
    public bool Ibd { get; init; }
    public bool ChronicKidneyDisease { get; init; }
    public double? KidneyProteinBudget { get; init; }
    public double? KidneyPotassiumBudget { get; init; }
    public double? KidneyPhosphorusBudget { get; init; }
    public FoodAllergens Allergens { get; init; }
    public bool Dysphagia { get; init; }
    public int? IddsiFoodLevel { get; init; }
    public int? IddsiDrinkLevel { get; init; }
    public string? SwallowingInstructions { get; init; }
    public bool Pku { get; init; }

    public bool Enabled => Liver || Stones || Digestive || Cardiovascular || Diabetes || HighBloodPressure || Reflux || LactoseIntolerance ||
        Hyperlipidemia || Gout || Ibs || Ibd || ChronicKidneyDisease || Allergens != FoodAllergens.None || Dysphagia || Pku;

    public bool UsesProblemFoods => Digestive || Reflux || LactoseIntolerance || Ibs || Ibd;
    public bool HasFoodGuidance => Enabled || FoodSafety.Enabled;
}

public sealed record HealthNutrition(double? Calories, double? SaturatedFat, double? Sodium, double? Sugar,
    double? Calcium, double? Fiber, double? Fat, double? Protein)
{
    public double? Carbohydrates { get; init; }
    public double? Cholesterol { get; init; }
    public double? AddedSugars { get; init; }
    public double? Oxalate { get; init; }
    public double? Potassium { get; init; }
    public double? Phosphorus { get; init; }
    public NutrientSources? Sources { get; init; }
    public FoodHealthEvidence? Evidence { get; init; }
}

public sealed record HealthReference(string Title, string Url);

public sealed record NutrientSource(string Title, string? Url = null)
{
    public HealthReference? AsReference() =>
        Uri.TryCreate(Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? new(Title, uri.AbsoluteUri) : null;
}

public sealed record NutrientSources(NutrientSource? AddedSugars, NutrientSource? Potassium, NutrientSource? Phosphorus)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NutrientSource? AvailableCarbohydrate { get; init; }
}

public sealed record FoodHealthEvidence(string? Ingredients = null, HealthReference? LabelSource = null,
    HealthReference? OxalateSource = null, bool FromCatalogIdentity = false)
{
    public bool FromUserLabel { get; init; }
}

public sealed record HealthNote(string Topic, string Level, string Message)
{
    public IReadOnlyList<HealthReference> References { get; init; } = [];
}

public static partial class HealthAdvisor
{
    public const string LiverSource = "https://www.niddk.nih.gov/health-information/liver-disease/nafld-nash/eating-diet-nutrition";
    public const string StoneSource = "https://www.niddk.nih.gov/health-information/urologic-diseases/kidney-stones/eating-diet-nutrition";
    public const string Disclaimer = "Educational guidance. Follow your clinician’s care plan when making dietary changes. Food values may be incomplete or outdated.";

    private const string Nutrients = "Recorded nutrients";
    private const string TradeOffs = "Potential dietary trade-offs";
    private const string LiverTopic = "Fatty liver";
    private const string StonesTopic = "Kidney stones";
    private const string HeartTopic = "Cardiovascular health";
    private const string DiabetesTopic = "Diabetes";
    private const string DigestionTopic = "Digestive tolerance";
    private const string BloodPressureTopic = "High blood pressure";
    private const string RefluxTopic = "Acid reflux (GERD)";
    private const string LactoseTopic = "Lactose intolerance";

    private static readonly HealthReference Liver = new("NIDDK · Fatty liver nutrition", LiverSource);
    private static readonly HealthReference Stones = new("NIDDK · Nutrition for kidney stones", StoneSource);
    private static readonly HealthReference Heart = new("American Heart Association · 2026 dietary guidance",
        "https://professional.heart.org/en/science-news/2026-dietary-guidance-to-improve-cardiovascular-health/top-things-to-know");
    private static readonly HealthReference Cholesterol = new("American Heart Association · High cholesterol",
        "https://www.heart.org/en/health-topics/cholesterol/prevention-and-treatment-of-high-cholesterol-hyperlipidemia/");
    private static readonly HealthReference Diabetes = new("CDC · Diabetes meal planning",
        "https://www.cdc.gov/diabetes/healthy-eating/diabetes-meal-planning.html");
    private static readonly HealthReference Digestion = new("NIDDK · Diet and digestive gas",
        "https://www.niddk.nih.gov/health-information/digestive-diseases/gas-digestive-tract/eating-diet-nutrition");
    private static readonly HealthReference BloodPressure = new("NHLBI · DASH and blood pressure",
        "https://www.nhlbi.nih.gov/education/dash-eating-plan");
    private static readonly HealthReference Reflux = new("NIDDK · Diet and acid reflux",
        "https://www.niddk.nih.gov/health-information/digestive-diseases/acid-reflux-ger-gerd-adults/eating-diet-nutrition");
    private static readonly HealthReference Lactose = new("NIDDK · Lactose intolerance and nutrition",
        "https://www.niddk.nih.gov/health-information/digestive-diseases/lactose-intolerance/eating-diet-nutrition");
    public static HealthReference NutritionLabelSource { get; } = new("FDA · Reading the Nutrition Facts label",
        "https://www.fda.gov/food/nutrition-facts-label/how-understand-and-use-nutrition-facts-label");

    private static readonly Regex NamedNuts = new(@"\b(?:almonds?|cashews?|peanuts?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex NamedSpinach = new(@"\bspinach\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OtherOxalateIngredients = new(@"\b(?:rhubarb|wheat[ -]bran)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<HealthReference> References => Array.AsReadOnly(new[]
        { Liver, Stones, Heart, Cholesterol, Diabetes, DiabetesNutrition, Digestion, BloodPressure, Reflux, Lactose,
            GoutSource, IbsSource, IbdSource, KidneySource, AllergySource, SwallowingSource, IddsiSource, PkuSource, NutritionLabelSource });

    public static IReadOnlyList<HealthNote> Evaluate(HealthProfile profile, HealthNutrition? nutrition,
        bool daily = false, string? foodName = null)
    {
        if (!profile.Enabled) return [];

        var notes = new List<HealthNote>();
        foodName ??= "";
        bool namesNuts = !daily && NamedNuts.IsMatch(foodName);
        bool namesSpinach = !daily && NamedSpinach.IsMatch(foodName);
        bool calciumOxalate = profile.Stones && profile.Stone == StoneType.CalciumOxalate;

        if (calciumOxalate && profile.Cardiovascular && (daily || namesNuts))
            notes.Add(Guidance(TradeOffs, "Nuts and oxalate",
                "Nuts can fit a heart-healthy eating pattern, and some are high in oxalate. Ask your care team which choices and portions fit your calcium oxalate stone plan.",
                Heart, Stones));

        if (calciumOxalate && profile.Diabetes && (daily || namesSpinach))
            notes.Add(Guidance(TradeOffs, "Spinach and oxalate",
                "Diabetes meal planning often includes nonstarchy vegetables such as spinach. If your calcium oxalate stone plan limits spinach, discuss other vegetables that fit both goals.",
                Diabetes, Stones));

        if (profile.Digestive && daily && (profile.Liver || profile.Cardiovascular || profile.Diabetes))
        {
            var sources = new List<HealthReference> { Digestion };
            if (profile.Liver) sources.Add(Liver);
            if (profile.Cardiovascular) sources.Add(Heart);
            if (profile.Diabetes) sources.Add(Diabetes);
            notes.Add(new(TradeOffs, "Fibre and digestive tolerance",
                "Fibre-rich foods can fit your other nutrition goals. Some foods or larger portions can increase gas or bloating. Choose foods and portions you tolerate and discuss persistent symptoms with your care team.")
                { References = sources.AsReadOnly() });
        }

        if (nutrition is not null)
        {
            AddNutrientNotes(notes, profile, nutrition, daily);
            if (!daily)
                foreach (var warning in ServingWarnings(nutrition))
                    notes.Add(Guidance("FDA serving warnings", "High in this portion", warning.Summary, NutritionLabelSource));
        }

        if (profile.Liver)
            notes.Add(Guidance(LiverTopic, "Food choices",
                "Choose unsaturated fats in place of saturated fats and whole grains in place of refined grains. Check added sugar in sweetened drinks. Discuss minimizing alcohol with your care team.",
                Liver));

        if (profile.Stones)
        {
            string stoneGuidance = profile.Stone switch
            {
                StoneType.CalciumOxalate => "Ask your care team about oxalate and dietary calcium for calcium oxalate stones. Published estimates are available for selected foods and preparations.",
                StoneType.UricAcid => "Purine values are unavailable in this catalog. Ask your care team about animal-protein portions for uric acid stones.",
                StoneType.CalciumPhosphate => "Ask your care team how sodium, dietary calcium and animal-protein portions fit your calcium phosphate stone plan.",
                StoneType.Cystine => "Ask your care team what fluid intake is appropriate for cystine stone prevention.",
                StoneType.Other => "Follow your care team’s advice for your specific stone type.",
                _ => "Stone type unknown. Ask your care team about stone analysis before making changes for oxalate or purines."
            };
            notes.Add(Guidance(StonesTopic, "Stone type and diet", stoneGuidance, Stones));

            if (calciumOxalate && !daily && (namesNuts || namesSpinach || OtherOxalateIngredients.IsMatch(foodName)))
                notes.Add(Guidance(StonesTopic, "Review ingredients",
                    "The food name mentions an ingredient that can be high in oxalate. Review the ingredient list and portion with your care team.",
                    Stones));

            notes.Add(Guidance(StonesTopic, "Fluids",
                "Follow your clinician’s fluid instructions, especially with an active stone or a fluid restriction.", Stones));
        }

        if (profile.Cardiovascular)
            notes.Add(Guidance(HeartTopic, "Heart health and cholesterol",
                "A heart-healthy pattern emphasizes whole grains, vegetables, fruit and healthy protein sources. Replacing sources of saturated fat with unsaturated fats can help manage LDL cholesterol. Consider sodium across the whole day.",
                Heart, Cholesterol));

        if (profile.Diabetes)
            notes.Add(DiabetesGuidance(profile));

        if (profile.Digestive)
            notes.Add(Guidance(DigestionTopic, "Food and portion choices",
                "Some high-fibre or high-fat foods can increase gas or bloating. Consider your own tolerance and portion size, and discuss persistent symptoms with your care team.",
                Digestion));

        if (profile.HighBloodPressure)
            notes.Add(Guidance(BloodPressureTopic, "Sodium and DASH",
                "Compare sodium across the day using your personal target. The DASH pattern emphasizes vegetables, fruit, and other nutrient-rich foods. " +
                (profile.ChronicKidneyDisease ? "Follow your kidney care plan for potassium when adapting DASH." : "Use your care team's advice on potassium and food choices."), BloodPressure));

        if (profile.Reflux)
            notes.Add(Guidance(RefluxTopic, "Food triggers",
                "Caffeine, mint, chocolate, citrus, tomato, high-fat and spicy foods can trigger reflux for some people. Identify your own triggers. If symptoms occur when lying down, meal timing before bed may matter.", Reflux));

        if (profile.LactoseIntolerance)
            notes.Add(Guidance(LactoseTopic, "Lactose and tolerance",
                "Check the ingredient list for milk, lactose, whey and milk powders. The amount of lactose you tolerate can vary by food and portion.", Lactose));

        AddCareGuidance(notes, profile);
        return notes;
    }

    public static string Format(IEnumerable<HealthNote> notes) =>
        string.Join("\n\n", notes.Select(note => $"{note.Topic} · {note.Level}\n{note.Message}"));

    private static void AddNutrientNotes(List<HealthNote> notes, HealthProfile profile, HealthNutrition nutrition, bool daily)
    {
        if (profile.Liver || profile.Cardiovascular || profile.Hyperlipidemia)
            notes.Add(Budget("Saturated fat", nutrition.SaturatedFat, profile.SaturatedFatBudget, "g", daily));

        if (profile.Stones || profile.Cardiovascular || profile.HighBloodPressure || profile.ChronicKidneyDisease)
            notes.Add(Budget("Sodium", nutrition.Sodium, profile.SodiumBudget, "mg", daily));

        if (profile.Stones)
        {
            string calcium = $"Dietary calcium: {Amount(nutrition.Calcium, "mg")}.";
            if (Known(nutrition.Calcium) && ValidTarget(profile.CalciumTarget))
                calcium += " " + Compare(nutrition.Calcium!.Value, profile.CalciumTarget!.Value, "mg", "target");
            notes.Add(new(Nutrients, "Information", calcium));
        }

        if (profile.Diabetes)
            notes.Add(Budget("Total carbohydrate", nutrition.Carbohydrates, profile.CarbohydrateBudget, "g", daily, reviewPortion: false));

        if (profile.ChronicKidneyDisease)
        {
            notes.Add(Budget("Protein", nutrition.Protein, profile.KidneyProteinBudget, "g", daily, reviewPortion: false));
            notes.Add(Budget("Potassium", nutrition.Potassium, profile.KidneyPotassiumBudget, "mg", daily, reviewPortion: false));
            notes.Add(Budget("Phosphorus", nutrition.Phosphorus, profile.KidneyPhosphorusBudget, "mg", daily, reviewPortion: false));
        }

        if (profile.Liver || profile.Diabetes || profile.Hyperlipidemia)
            notes.Add(new(Nutrients, "Information", $"Total sugar: {Amount(nutrition.Sugar, "g")}. Added sugar: {Amount(nutrition.AddedSugars, "g")}."));

        if (!daily && Known(nutrition.Oxalate))
        {
            string message = $"Estimated oxalate for this portion: {Amount(nutrition.Oxalate, "mg")}.";
            notes.Add(nutrition.Evidence?.OxalateSource is HealthReference source
                ? Guidance(Nutrients, "Oxalate estimate", message, source)
                : new HealthNote(Nutrients, "Oxalate estimate", message));
        }

        if (profile.Liver || profile.Cardiovascular || profile.Diabetes || profile.Digestive || profile.Hyperlipidemia)
            notes.Add(new(Nutrients, "Information", $"Fibre: {Amount(nutrition.Fiber, "g")}."));

        if (profile.Cardiovascular)
            notes.Add(new(Nutrients, "Information", $"Dietary cholesterol: {Amount(nutrition.Cholesterol, "mg")}."));

        if (profile.Digestive)
            notes.Add(new(Nutrients, "Information", $"Total fat: {Amount(nutrition.Fat, "g")}."));
    }

    private static HealthNote Budget(string label, double? value, double? target, string unit, bool daily,
        bool reviewPortion = true)
    {
        string amount = $"{label}: {Amount(value, unit)}.";
        if (!Known(value))
            return new(Nutrients, "Unknown", $"{amount} A full {(daily ? "daily total" : "portion amount")} is needed to compare with a budget.");
        if (!ValidTarget(target))
            return new(Nutrients, "Information", $"{amount} Set a personal daily budget to compare.");

        double fraction = value!.Value / target!.Value;
        string level = TargetRemaining(target.Value, value.Value) < 0 ? "Over budget" : !daily && reviewPortion && fraction >= 0.2 ? "Review portion" : "Information";
        return new(Nutrients, level, $"{amount} {Compare(value.Value, target.Value, unit, "budget")}");
    }

    private static string Compare(double value, double target, string unit, string kind)
    {
        double fraction = value / target;
        string comparison = double.IsFinite(fraction) ? $"{fraction:P0} of your daily {kind} of " : $"Your daily {kind} is ";
        return $"{comparison}{Amount(target, unit)}.";
    }

    private static HealthNote Guidance(string topic, string level, string message, params HealthReference[] sources) =>
        new(topic, level, message) { References = Array.AsReadOnly(sources) };

    private static bool Known(double? value) => value is double number && double.IsFinite(number) && number >= 0;

    private static bool ValidTarget(double? value) => Known(value) && value > 0;

    public static double TargetRemaining(double target, double amount)
    {
        double remaining = target - amount;
        // Ignore binary rounding at the target when portions have decimal amounts.
        return Math.Abs(remaining) <= Math.Max(target, amount) * 1e-12 ? 0 : remaining;
    }

    private static string Amount(double? value, string unit) => Known(value) ? $"{value:0.##} {unit}" : "unknown";
}
