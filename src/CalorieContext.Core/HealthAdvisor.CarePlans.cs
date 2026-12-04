using System.Text.RegularExpressions;

namespace CalorieContext.Core;

public sealed record MealCarbohydrates(string Meal, double? Logged);

public static partial class HealthAdvisor
{
    private const string LipidsTopic = "High cholesterol or triglycerides";
    private const string GoutTopic = "Gout";
    private const string IbsTopic = "Irritable bowel syndrome (IBS)";
    private const string IbdTopic = "Inflammatory bowel disease (IBD)";
    private const string KidneyTopic = "Chronic kidney disease (CKD)";
    private const string AllergyTopic = "Food allergies";
    private const string SwallowingTopic = "Dysphagia";
    private const string PkuTopic = "Phenylketonuria (PKU)";

    private static readonly HealthReference DiabetesNutrition = new("ADA · Carb counting and diabetes",
        "https://diabetes.org/food-nutrition/understanding-carbs/carb-counting-and-diabetes");
    private static readonly HealthReference GoutSource = new("ACR · Gout management guideline",
        "https://doi.org/10.1002/art.41247");
    private static readonly HealthReference IbsSource = new("ACG · Low FODMAP and reintroduction",
        "https://gi.org/guidelines/low-fodmap-diet/");
    private static readonly HealthReference FodmapSource = new("Monash University · FODMAP ingredients on labels",
        "https://www.monashfodmap.com/blog/food-processing-and-fodmaps-what-you/");
    private static readonly HealthReference IbdSource = new("AGA · Diet and nutrition in IBD",
        "https://gastro.org/clinical-guidance/diet-and-nutritional-therapies-in-patients-with-ibd/");
    private static readonly HealthReference KidneySource = new("NIDDK · Eating with chronic kidney disease",
        "https://www.niddk.nih.gov/health-information/kidney-disease/chronic-kidney-disease-ckd/healthy-eating-adults-chronic-kidney-disease");
    private static readonly HealthReference AllergySource = new("FDA · Food allergy labeling",
        "https://www.fda.gov/food/nutrition-food-labeling-and-critical-foods/food-allergies");
    private static readonly HealthReference SwallowingSource = new("ASHA · Adult dysphagia",
        "https://www.asha.org/practice-portal/clinical-topics/adult-dysphagia/");
    private static readonly HealthReference IddsiSource = new("IDDSI · Food texture and drink thickness",
        "https://www.iddsi.org/standards/framework");
    private static readonly HealthReference PkuSource = new("FDA · Aspartame and phenylketonuria",
        "https://www.fda.gov/food/food-additives-petitions/aspartame-and-other-sweeteners-food");
    private static readonly HealthReference PkuDiet = new("MedlinePlus · Phenylketonuria",
        "https://medlineplus.gov/ency/article/001166.htm");

    private static readonly Regex PurineSources = FoodSafety.Words(@"(?:beef|veal|pork|lamb|chicken|turkey)\s+(?:livers?|kidneys?)|organ\s+meats?|sweetbreads?|sardines?(?!\s+(?:oil|flavou?ring))|anchov(?:y|ies)(?!\s+(?:oil|flavou?ring))");
    private static readonly Regex PurineNameExclusion = FoodSafety.Words(@"oil|extract|flavou?ring|flavou?red|vegan|vegetarian|plant[ -]based|substitute");
    private static readonly Regex OffalCategory = FoodSafety.Words(@"offal|organ\s+meats?|variety\s+meats\s+and\s+by-products");
    private static readonly Regex FodmapSources = FoodSafety.Words(@"(?:onion|garlic)\s+(?:powder|salt|extract)|(?:onions?|garlic)(?![\s-]+(?:infused|oil))|inulin|chicory\s+root(?:\s+fi(?:ber|bre))?|sorbitol|mannitol|xylitol|maltitol|isomalt");
    private static readonly Regex PotassiumSalt = FoodSafety.Words(@"potassium\s+chloride");
    private static readonly Regex PhosphateAdditive = FoodSafety.Words(@"phosphoric\s+acid|(?:mono|di|tri)?(?:sodium|potassium|calcium|magnesium)\s+(?:di|tri|poly|pyro|hexameta|tripoly)?phosphates?|(?:pyro|poly|hexameta|tripoly)phosphates?");
    private static readonly Regex PhenylalanineSources = FoodSafety.Words(@"aspartame(?:[\s-]+acesulfame(?:[\s-]+salt)?)?|phenylalanine|e[\s-]*(?:951|962)");

    private static HealthNote DiabetesGuidance(HealthProfile profile)
    {
        string typeAdvice = profile.DiabetesType switch
        {
            DiabetesKind.Type1 => "Type 1 diabetes. Use the total carbohydrate in the meal with your prescribed insulin plan.",
            DiabetesKind.Type2 => "Type 2 diabetes. Use the meal and daily carbohydrate goals agreed with your care team.",
            DiabetesKind.Prediabetes => "Prediabetes. Use your personal carbohydrate goals and consider the whole meal and your overall eating pattern.",
            _ => "Use the meal and daily carbohydrate goals agreed with your care team."
        };
        return Guidance(DiabetesTopic, "Carbohydrates and meal planning", typeAdvice +
            " Total carbohydrate includes sugars, starch and fiber. Glycemic load requires a measured glycemic index and available carbohydrate. Meal totals follow the selected meal or snack.", Diabetes, DiabetesNutrition);
    }

    private static void AddCareGuidance(List<HealthNote> notes, HealthProfile profile)
    {
        if (profile.Hyperlipidemia)
            notes.Add(Guidance(LipidsTopic, "Fats, added sugars and fiber",
                "Replace sources of saturated and trans fat with unsaturated fats. Consider added sugar and alcohol with your triglyceride plan. Foods such as oats and beans can supply soluble fiber. Catalog fiber values are for total fiber.", Heart, Cholesterol));
        if (profile.Gout)
            notes.Add(Guidance(GoutTopic, "Purines, alcohol and added sweeteners",
                "The ACR conditionally recommends limiting purines, alcohol and high-fructose corn syrup for people with gout. Use your care plan when choosing portions. The catalog does not quantify purines.", GoutSource));
        if (profile.Ibs)
            notes.Add(Guidance(IbsTopic, "Personal triggers and FODMAPs",
                "A limited low-FODMAP trial followed by reintroduction can help identify triggers. A dietitian can help with the trial and reintroduction. Ingredient matches identify possible sources. Serving size and personal tolerance matter.", IbsSource, FodmapSource));
        if (profile.Ibd)
            notes.Add(Guidance(IbdTopic, "Nutrition during flares and remission",
                "Use the nutrition plan for your Crohn’s disease or ulcerative colitis, including any guidance for a flare or stricture. Record foods that worsen your symptoms. Your team can check for nutritional deficiencies and adjust your plan.", IbdSource));
        if (profile.ChronicKidneyDisease)
            notes.Add(Guidance(KidneyTopic, "Individual kidney nutrition targets",
                "Use the sodium, protein, potassium and phosphorus targets agreed with your kidney team. Targets depend on blood results and treatment. A listed additive identifies an ingredient source. A reported nutrient amount covers the whole food.", KidneySource));
        if (profile.Allergens != FoodAllergens.None)
            notes.Add(Guidance(AllergyTopic, "Verify the current label",
                "Review the current ingredient list, Contains statement and cross-contact information for your selected allergens. Check with the manufacturer or food provider when the information is incomplete. Formulas and handling can change.", AllergySource));
        if (profile.Dysphagia)
            notes.Add(Guidance(SwallowingTopic, "Prescribed texture and drink thickness",
                SwallowingPlan(profile) + " Check the food and drink as served. Follow the texture and thickness recommendations from your swallowing clinician.", SwallowingSource, IddsiSource));
        if (profile.Pku)
            notes.Add(Guidance(PkuTopic, "Phenylalanine plan",
                "Aspartame contains phenylalanine. Use the measured phenylalanine values and medical-food plan prescribed by your metabolic care team. The phenylalanine amount is unavailable in this catalog.", PkuSource, PkuDiet));
    }

    private static string SwallowingPlan(HealthProfile profile)
    {
        List<string> plan = [];
        if (profile.IddsiFoodLevel is >= 3 and <= 7) plan.Add($"Food level {profile.IddsiFoodLevel}");
        if (profile.IddsiDrinkLevel is >= 0 and <= 4) plan.Add($"Drink level {profile.IddsiDrinkLevel}");
        if (!string.IsNullOrWhiteSpace(profile.SwallowingInstructions)) plan.Add(profile.SwallowingInstructions.Trim());
        return plan.Count == 0 ? "Use your prescribed IDDSI plan." : $"Your plan · {string.Join(" · ", plan)}.";
    }
}
