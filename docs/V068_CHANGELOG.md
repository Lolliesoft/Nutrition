# CalorieContext v0.6.8 — Canadian minerals, UK foods, and health history

## Food databases

- **Health Canada Canadian Nutrient File 2026** now imports reported potassium and phosphorus in milligrams. If you already have Canada installed, open **Tools → Update database**, enable **Allow manual refresh / repair of installed databases**, select **Health Canada — Canadian Nutrient File**, and choose **Install selected sources**. Open **Nutrition Facts → Nutrient sources** to see the CNF edition and food code. [Health Canada data](https://open.canada.ca/data/en/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109)
- **UK CoFID 2021** is available in the same manager. Select it and choose **Install selected sources** to download the official workbook. Use **UK CoFID** in the **Foods** source filter. The import preserves the workbook's 100 g portions and the 100 mL basis for drinks in its alcoholic beverage group. Source notes identify the CoFID food code and name. CoFID expresses carbohydrate and total sugars as monosaccharide equivalents. Those values remain blank in the current total carbohydrate and total sugars fields. Trace values appear as unknown. [CoFID workbook and data guide](https://www.gov.uk/government/publications/composition-of-foods-integrated-dataset-cofid)
- Foods logged after the import save the mineral amounts and their sources. Diary edits, copied days, and saved meals use the recorded amounts for the new portions.

For a quick check, choose **100 g** of **Banana, raw** from Health Canada and look for **358 mg potassium** and **22 mg phosphorus**. The UK entry **Bananas, flesh only** shows **330 mg potassium** and **23 mg phosphorus** per 100 g. The Canadian code is **1704** and the UK code is **14-318**. [Canadian data](https://open.canada.ca/data/en/dataset/1b6139bd-ed7e-4043-bc28-ff00e10f3109) · [UK data](https://www.gov.uk/government/publications/composition-of-foods-integrated-dataset-cofid)

## Health Dashboard and check-ins

- **Tools → Health Dashboard** has new opt-in trends for CKD, high cholesterol or triglycerides, IBS, and IBD. CKD trends show potassium, phosphorus, sodium, and protein. The chart shows the subtotal on days with partial coverage and compares complete days with the prescribed maximums entered in **Health Advisor**.
- **Food and check-in history…** shows fatigue, joint symptoms, notes, and foods for the selected date. Choose a 7-, 14-, 30-, or 90-day view and select **Open diary date** to review the original log.
- The **Lab results** tab in that window lets you record, edit, and remove results by date. Enter the test name, the result as reported, and any units or reference range supplied by the lab. Entries are stored in the local diary.

## Data attribution

Contains information licensed under the Open Government Licence – Canada. [Licence](https://open.canada.ca/en/open-government-licence-canada)

Contains public sector information licensed under the Open Government Licence v3.0. CoFID source is Public Health England's *McCance and Widdowson’s Composition of Foods Integrated Dataset 2021*. CalorieContext selects supported columns and displays values for the chosen serving. [CoFID](https://www.gov.uk/government/publications/composition-of-foods-integrated-dataset-cofid) · [Licence](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/)
