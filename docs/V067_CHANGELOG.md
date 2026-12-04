# CalorieContext v0.6.7 — Reported nutrients and sources

## Update USDA data

In **Tools → Update database**, choose **Import USDA nutrient values from ZIP…** and select a saved FoodData Central CSV archive. This adds reported added sugars, potassium, and phosphorus to foods whose exact USDA record appears in both the archive and your installed catalog. If you need to download the data again, enable **Allow manual refresh / repair of installed databases**, select **USDA FoodData Central**, and choose **Install selected sources**. Full installs and refreshes include the new values. [USDA FoodData Central downloads](https://fdc.nal.usda.gov/download-datasets/)

## Review a food or diary entry

- **Nutrition Facts** shows potassium and any recorded phosphorus. Expand **Nutrient sources** for the source of each displayed amount. USDA sources carry the record number, publication date when available, and a link to the record data. The app scales each reported amount to the selected portion. USDA includes analyzed food data and manufacturer label data. [USDA data documentation](https://fdc.nal.usda.gov/data-documentation/) · [USDA branded-food documentation](https://fdc.nal.usda.gov/GBFPD_Documentation/)
- Use **Food label…** from the food’s context menu to enter the serving amount and any added sugars in grams or minerals in milligrams printed on your package. Each manual value takes precedence for that nutrient. Leaving a field blank uses the available catalog value. Zero can be entered when the label reports zero.
- New diary entries keep the recorded amounts and sources through quantity edits, copied days, and saved meals. Open a diary entry to see its recorded sources. Older entries keep their original nutrition. Use **Diary layout** to show the optional potassium and phosphorus columns.
- The existing **Health checks** serving warning uses reported added sugars at 20% of the FDA Daily Value or above. Total sugars and added sugars have separate fields. High-fructose corn syrup listed in the ingredients can still trigger an ingredient alert when added-sugar grams are unavailable. [FDA Nutrition Facts label guidance](https://www.fda.gov/food/nutrition-facts-label/how-understand-and-use-nutrition-facts-label)
- Under **Health Advisor → Care plans**, enable **Chronic kidney disease (CKD)** and enter daily potassium and phosphorus maximums if your kidney care plan provides them. The portion check compares the proposed portion plus the day's recorded intake against those limits when data is available. Ingredient cues for potassium chloride and phosphates still appear. [NIDDK guidance for adults with CKD](https://www.niddk.nih.gov/health-information/kidney-disease/chronic-kidney-disease-ckd/healthy-eating-adults-chronic-kidney-disease)

## Try it

With USDA Foundation Foods installed, find **Bananas, ripe and slightly ripe, raw** and open the **100 g** portion. FDC record **1105314** shows **326 mg potassium** and **22 mg phosphorus**. For a package test, choose a food whose label lists added sugars. Enter the label's serving amount and sugars, open **Add to diary**, and check that the amount and source scale with the chosen portion. [USDA banana record](https://fdc.nal.usda.gov/portal-data/external/1105314)
