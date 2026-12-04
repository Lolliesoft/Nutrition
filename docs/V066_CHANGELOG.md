# CalorieContext v0.6.6 — Condition and allergy guidance

Open **Health Advisor → Profile** for existing conditions and personal targets, **Care plans** for the new clinical options, and **Allergies** for the FDA's nine major allergen groups. **Food safety** contains the celiac and ingredient settings. The checks are opt-in. Add a food or drag it to a meal to see the portion checks. **Why?** shows calculations and guidance.

## Metabolic and endocrine conditions

- **Diabetes and prediabetes** can specify Type 1, Type 2, or prediabetes. Set an optional carbohydrate limit per meal or snack in addition to the daily limit. The same meal limit applies to the selected meal or snack. The calculation uses recorded total carbs for that group, including the proposed portion. A missing recorded value leaves that comparison unknown. The tracker uses meal groups for this comparison. Glycemic load requires a measured glycemic index and available carbohydrate, and insulin dosing follows the user's prescribed plan. [ADA carb-counting guidance](https://diabetes.org/food-nutrition/understanding-carbs/carb-counting-and-diabetes) · [ADA 2026 Standards of Care](https://doi.org/10.2337/dc26-S005)
- **High cholesterol or triglycerides** checks the personal saturated-fat target and highlights declared sources of industrial trans fat, high reported added sugar, and identified alcoholic drinks. It shows total fiber when recorded. Soluble fiber needs separate data. [American Heart Association dietary guidance](https://professional.heart.org/en/science-news/2026-dietary-guidance-to-improve-cardiovascular-health/top-things-to-know) · [FDA on trans fat](https://www.fda.gov/food/food-additives-petitions/trans-fat)
- **Fatty liver (MASLD/NAFLD)** pairs saturated-fat comparisons with reported added sugar, declared high-fructose corn syrup, and identified alcoholic drinks. The FDA's serving warning still uses documented grams. [NIDDK on fatty liver nutrition](https://www.niddk.nih.gov/health-information/liver-disease/nafld-nash/eating-diet-nutrition)
- **Gout** flags selected purine sources such as organ meats, sardines, and anchovies when the product or ingredient evidence supports the match. It also highlights identified alcoholic drinks and high-fructose corn syrup. Purine quantities remain unknown. [ACR gout guideline](https://doi.org/10.1002/art.41247) · [ACR gout fact sheet](https://rheumatology.org/Portals/0/Files/Gout-Fact-Sheet.pdf)

## Digestive conditions

- **Celiac disease** continues to flag declared gluten sources and possible cross-contact separately and prompts a package check for oats, malt, or wheat starch. [NIDDK celiac nutrition](https://www.niddk.nih.gov/health-information/digestive-diseases/celiac-disease/eating-diet-nutrition) · [FDA gluten-free labeling](https://www.fda.gov/food/nutrition-food-labeling-and-critical-foods/questions-and-answers-gluten-free-food-labeling-final-rule)
- **IBS** recognizes selected FODMAP ingredient names such as garlic powder, onion, inulin, and sorbitol. Use **Problem Foods** to record your tolerance. The sourced guidance covers a limited trial and reintroduction. FODMAP quantity and tolerance are individual and portion-dependent. [ACG low-FODMAP guidance](https://gi.org/guidelines/low-fodmap-diet/) · [Monash University label examples](https://www.monashfodmap.com/blog/food-processing-and-fodmaps-what-you/)
- **IBD** uses personal problem-food marks and guidance for a prescribed Crohn’s or ulcerative colitis nutrition plan, including needs that can change with flares or strictures. [AGA diet and nutritional therapies in IBD](https://gastro.org/clinical-guidance/diet-and-nutritional-therapies-in-patients-with-ibd/)
- **GERD** matches additional declared ingredients such as citrus juice and chili. The guidance covers personal triggers and timing for symptoms when lying down. [NIDDK reflux nutrition](https://www.niddk.nih.gov/health-information/digestive-diseases/acid-reflux-ger-gerd-adults/eating-diet-nutrition)

## Blood pressure and kidney conditions

- **High blood pressure** compares recorded sodium with the personal target and links to DASH. If CKD is enabled, the guidance reminds you to follow your kidney team's potassium instructions when adapting DASH. [NHLBI DASH eating plan](https://www.nhlbi.nih.gov/education/dash-eating-plan)
- **CKD** uses the sodium target and an optional prescribed protein maximum. The ingredient check highlights potassium chloride and phosphate additives when listed. Potassium and phosphorus amounts require measured data. [NIDDK healthy eating for adults with CKD](https://www.niddk.nih.gov/health-information/kidney-disease/chronic-kidney-disease-ckd/healthy-eating-adults-chronic-kidney-disease)
- **Kidney stones** uses the selected stone type for sodium, dietary calcium, oxalate, animal-protein and hydration guidance. Selected foods have sourced oxalate estimates. Purine amounts require measured data, and fluid targets follow the clinician's instructions. [NIDDK kidney stone nutrition](https://www.niddk.nih.gov/health-information/urologic-diseases/kidney-stones/eating-diet-nutrition)

## Allergies, lactose intolerance, dysphagia and PKU

- **Food allergies** checks selected allergen names. A declaration gets a red review alert. A cross-contact statement is a yellow check. Missing or unmatched text prompts verification of the current label and preparation. **Lactose intolerance** has its own tolerance check for the milk sugar lactose. It can be used alongside the milk allergy check. [FDA food allergies](https://www.fda.gov/food/nutrition-food-labeling-and-critical-foods/food-allergies) · [NIDDK lactose intolerance](https://www.niddk.nih.gov/health-information/digestive-diseases/lactose-intolerance/eating-diet-nutrition)
- **Dysphagia** can save your prescribed IDDSI food level, drink level and preparation instructions. Add Food reminds you to verify the food and drink as served. A clinician's assessment and the actual preparation determine what can be served. [ASHA adult dysphagia](https://www.asha.org/practice-portal/clinical-topics/adult-dysphagia/) · [IDDSI framework](https://www.iddsi.org/standards/framework)
- **PKU** flags declared aspartame or phenylalanine sources, including matching E numbers. Phenylalanine quantity remains unverified and is managed with the prescribed plan. [FDA on aspartame and PKU](https://www.fda.gov/food/food-additives-petitions/aspartame-and-other-sweeteners-food) · [MedlinePlus on PKU](https://medlineplus.gov/ency/article/001166.htm)

## Try the label checks

Search these barcodes in **Foods** and select the listed published date if several records appear. With the corresponding profile option enabled, open **Add to diary** and expand **Health checks → Why?**. Use **Cancel** when finished reviewing.

| USDA record | Barcode and published date | Expected finding |
| --- | --- | --- |
| Jif 48 oz Creamy Peanut Butter | `00051500240946` · October 22, 2026 | Peanut declaration when the peanut allergy check is enabled |
| Diet Coke Fridge Pack | `00049000028911` · September 18, 2025 | Aspartame for PKU and phosphoric acid for CKD |
| Taylor Farms Roasted Garlic Chopped Kit | `00030223024316` · October 28, 2021 | Garlic ingredient review with IBS |

## Keyboard shortcuts

| Menu | Shortcut |
| --- | --- |
| File | Alt+F |
| Edit | Alt+E |
| View | Alt+V |
| Tools | Alt+T |
| Help | Alt+H |

Use the arrow keys to move in a menu, Enter to select, and Esc to close. F1 opens CalorieContext help.
