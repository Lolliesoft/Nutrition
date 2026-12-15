using CalorieContext.Mobile;

internal static class MobileNutritionLabelChecks
{
    internal static void Run()
    {
        var us = Read(
            "Nutrition Facts",
            "3 servings per container",
            "Serving size 1/2 cup (40g)",
            "Amount per serving",
            "Calories 150",
            "Total Fat 4g 5%",
            "Saturated Fat 1.5g 8%",
            "Trans Fat 0g",
            "Cholesterol 15mg 5%",
            "Sodium 1,200mg 52%",
            "Total Carbohydrate 24g 9%",
            "Dietary Fiber 3g 11%",
            "Total Sugars 4g",
            "Includes 0g Added Sugars 0%",
            "Protein 6g",
            "Vitamin D 0.002mg 10%",
            "Vitamin C 25%",
            "Vitamin B12 0 μg 0%",
            "Iron <1mg 4%",
            "Folate 100 mcg DFE (60 mcg folic acid) 25%",
            "Ingredients: oats, sugar.",
            "Potassium 999 mg");
        Ready(us, "1/2 cup (40 g)");
        Check(us.Measurements == new ServingMeasurements(40, 3), "A clear U.S. label supplies both portion measurements.");
        Amount(us, nameof(Nutrition.Calories), 150);
        Amount(us, nameof(Nutrition.Fat), 4);
        Amount(us, nameof(Nutrition.Protein), 6);
        Amount(us, nameof(Nutrition.Carbs), 24);
        Amount(us, nameof(NutritionDetails.SaturatedFat), 1.5);
        Amount(us, nameof(NutritionDetails.TransFat), 0);
        Amount(us, nameof(NutritionDetails.Cholesterol), 15);
        Amount(us, nameof(NutritionDetails.Sodium), 1200);
        Amount(us, nameof(NutritionDetails.Fiber), 3);
        Amount(us, nameof(NutritionDetails.TotalSugars), 4);
        Amount(us, nameof(NutritionDetails.AddedSugars), 0);
        Amount(us, nameof(NutritionDetails.VitaminD), 2);
        Amount(us, nameof(NutritionDetails.VitaminB12), 0);
        Missing(us, nameof(NutritionDetails.VitaminC), "Vitamin C");
        Missing(us, nameof(NutritionDetails.Iron), "Iron");
        Missing(us, nameof(NutritionDetails.TotalFolate), "Total Folate");
        Check(!us.Amounts.ContainsKey(nameof(NutritionDetails.Potassium)), "Text below the ingredients heading is outside the panel.");

        var ca = Read(
            "Nutrition Facts / Valeur nutritive",
            "Per 3/4 cup (175 g) / pour 3/4 tasse (175 g)",
            "Calories 110||% Daily Value*",
            "Fat / Lipides 2,5 g 3 %",
            "Saturated / saturés 1,5 g",
            "+ Trans / trans 0 g 8 %",
            "Carbohydrate / Glucides 14 g",
            "Fibre / Fibres 2 g 7 %",
            "Sugars / Sucres 10 g 10 %",
            "Protein / Protéines 8 g",
            "Sodium 1 210 mg 53 %",
            "Potassium 0,25 g 5 %",
            "Fer / Iron 0,6 mg 3 %",
            "Vitamine C / Vitamin C 1,5 mg 2 %",
            "Magnesium / Magnésium 1,250 mg");
        Ready(ca, "3/4 cup (175 g)");
        Check(ca.Measurements == new ServingMeasurements(175, null), "The two translations describe a single gram amount.");
        Amount(ca, nameof(Nutrition.Calories), 110);
        Amount(ca, nameof(Nutrition.Fat), 2.5);
        Amount(ca, nameof(NutritionDetails.SaturatedFat), 1.5);
        Amount(ca, nameof(NutritionDetails.TransFat), 0);
        Amount(ca, nameof(NutritionDetails.Fiber), 2);
        Amount(ca, nameof(NutritionDetails.Sodium), 1210);
        Amount(ca, nameof(NutritionDetails.Iron), 0.6);
        Amount(ca, nameof(NutritionDetails.VitaminC), 1.5);
        Amount(ca, nameof(NutritionDetails.Potassium), 250);
        Missing(ca, nameof(NutritionDetails.Magnesium), "Magnesium");

        var dual = Read(
            "Nutrition Facts",
            "2 servings per container",
            "Serving size 1 cup (100 g)",
            "|Per serving|Per container",
            "Calories|150|300",
            "Total Fat|4 g 5%|8 g 10%",
            "Sodium||420 mg 18%",
            "Dietary Fiber|4|8 g 29%",
            "Includes|0 g Added Sugars 0%|0 g 0%",
            "Protein|6 g|12 g",
            "Vitamin C|20 mg 22%|40 mg 44%");
        Ready(dual, "1 cup (100 g)");
        Check(dual.Measurements == new ServingMeasurements(100, 2), "The package count is read independently of the two nutrient columns.");
        Check(dual.HasServingColumn, "The two amounts columns were identified.");
        Amount(dual, nameof(Nutrition.Calories), 150);
        Amount(dual, nameof(Nutrition.Fat), 4);
        Amount(dual, nameof(NutritionDetails.AddedSugars), 0);
        Amount(dual, nameof(Nutrition.Protein), 6);
        Amount(dual, nameof(NutritionDetails.VitaminC), 20);
        Missing(dual, nameof(NutritionDetails.Sodium), "Sodium");
        Missing(dual, nameof(NutritionDetails.Fiber), "Dietary Fiber");

        var reverse = Read("Nutrition Facts", "Serving size 1 packet (25g)", "|Per container|Per serving",
            "Calories|200|100", "Sodium|60 mg|30 mg", "Protein|4 g|2 g");
        Ready(reverse, "1 packet (25 g)");
        Amount(reverse, nameof(Nutrition.Calories), 100);
        Amount(reverse, nameof(NutritionDetails.Sodium), 30);

        var split = Read("Nutrition Facts", "Serving size", "1 bar (40g)", "|Per|Per", "|Serving|Container",
            "Calories|200|400", "Total Fat|3 g|6 g", "Total Sugars|0 g|0 g");
        Ready(split, "1 bar (40 g)");
        Amount(split, nameof(Nutrition.Calories), 200);
        Amount(split, nameof(NutritionDetails.TotalSugars), 0);

        var unclear = Read("Nutrition Facts", "Serving size 1 cup (80 g)", "||Per container", "Calories||220", "Sodium||420 mg");
        Check(unclear.Problem?.Contains("columns", StringComparison.Ordinal) == true && unclear.Amounts.Count == 0,
            "An isolated container heading must not let the container values into the draft.");

        var partial = Read("Nutrition Facts", "Calories 150 300", "Fat 3 g 6 g", "Protein 4 g", "Sodium 90 mg", "Sodium 120 mg",
            "Saturated + Trans 1.5 g", "Potassium 3%", "Cholesterol - 7 mg", "Vitamin D 80 IU");
        Ready(partial, null);
        Amount(partial, nameof(Nutrition.Protein), 4);
        Missing(partial, nameof(Nutrition.Calories), "Calories");
        Missing(partial, nameof(Nutrition.Fat), "Total fat");
        Missing(partial, nameof(NutritionDetails.Sodium), "Sodium");
        Missing(partial, nameof(NutritionDetails.SaturatedFat), "Saturated Fat");
        Missing(partial, nameof(NutritionDetails.TransFat), "Trans Fat");
        Missing(partial, nameof(NutritionDetails.Potassium), "Potassium");
        Missing(partial, nameof(NutritionDetails.Cholesterol), "Cholesterol");
        Missing(partial, nameof(NutritionDetails.VitaminD), "Vitamin D");
        Check(partial.NeedsReview.Contains("Serving size"), "A missing serving size prompts review.");

        var mixedFraction = Read("Nutrition Facts", "Serving size 1½ cups (60g)", "Calories 125");
        Ready(mixedFraction, "1 1/2 cups (60 g)");
        Check(mixedFraction.Measurements == new ServingMeasurements(60, null), "Household fractions use the explicitly printed gram equivalent.");
        Amount(mixedFraction, nameof(Nutrition.Calories), 125);

        var french = Read("Valeur nutritive", "2,5 portions par contenant", "Pour 1 tranche (37,5 g)", "Calories 130");
        Check(french.Measurements == new ServingMeasurements(37.5, 2.5), "French decimal commas work for weight and count.");
        var approximate = Read("Nutrition Facts", "About 2.5 servings per container", "Serving size 1 cup (250 mL)", "Calories 225");
        Check(approximate.Problem is null && !approximate.Measurements.HasValues,
            "A volume and an approximate package count leave both measurements for confirmation.");
        var conflicting = Read("Nutrition Facts", "2 servings per container", "3 servings per container",
            "Serving size 1/2 g", "Calories 1");
        Check(conflicting.Problem is null && !conflicting.Measurements.HasValues,
            "Conflicting counts and a fraction without an explicit decimal gram equivalent are left blank.");
        var unclearWeight = NutritionLabelReader.Read([
            new("Nutrition Facts", 20, 20, 200, 42), new("Serving size 1 slice", 20, 59, 215, 82),
            new("(40 g)", 220, 59, 283, 82, .40f), new("2", 20, 92, 31, 116, .42f),
            new("servings per container", 36, 92, 230, 116), new("Calories 150", 20, 128, 155, 151)]);
        Check(!unclearWeight.Measurements.HasValues && unclearWeight.Amounts.ContainsKey(nameof(Nutrition.Calories)),
            "A readable label can prefill nutrients while leaving uncertain measurement digits blank.");

        var plain = Read("Plate of tacos", "Calories 150", "Sodium 1 mg");
        Check(plain.Problem is not null && plain.Amounts.Count == 0, "Only a Nutrition Facts panel can prefill a food.");

        var lowConfidence = NutritionLabelReader.Read([
            new("Nutrition Facts", 20, 20, 205, 45), new("Calories", 20, 65, 100, 90), new("150", 300, 65, 338, 90),
            new("Sodium", 20, 110, 93, 135), new("42", 300, 110, 328, 135, 0.35f), new("mg", 332, 110, 358, 135)]);
        Amount(lowConfidence, nameof(Nutrition.Calories), 150);
        Missing(lowConfidence, nameof(NutritionDetails.Sodium), "Sodium");

        Console.WriteLine("Android label scans keep serving columns, bilingual amounts, units, and missing values distinct.");
    }

    private static NutritionLabelDraft Read(params string[] lines)
    {
        var words = new List<NutritionLabelWord>();
        for (int row = 0; row < lines.Length; row++)
        {
            var columns = lines[row].Split('|');
            for (int column = 0; column < columns.Length; column++)
            {
                int x = column switch { 0 => 20, 1 => 420, _ => 660 };
                foreach (var word in columns[column].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    int width = word.Length * 10;
                    words.Add(new(word, x, 20 + row * 32, x + width, 39 + row * 32));
                    x += width + 9;
                }
            }
        }
        return NutritionLabelReader.Read(words.AsEnumerable().Reverse());
    }

    private static void Ready(NutritionLabelDraft draft, string? serving) =>
        Check(draft.Problem is null && draft.Serving == serving,
            $"Expected a draft for '{serving}', got '{draft.Serving}' and '{draft.Problem}'.");

    private static void Amount(NutritionLabelDraft draft, string key, double value) =>
        Check(draft.Amounts.TryGetValue(key, out double actual) && Math.Abs(actual - value) < 0.00001,
            $"{key}: expected {value}, got {draft.Amounts.GetValueOrDefault(key, double.NaN)}.");

    private static void Missing(NutritionLabelDraft draft, string key, string name) =>
        Check(!draft.Amounts.ContainsKey(key) && draft.NeedsReview.Contains(name), $"{name} should be blank and flagged.");

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
