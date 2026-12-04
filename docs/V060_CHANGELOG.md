# CalorieContext v0.6.0 — Advanced Health Advisor

## Add Food health checks

- Each enabled condition has a colour and a short reason below the serving and quantity controls. Green means the named target fits. Yellow flags an ingredient, personal trigger, or a portion using at least 80% of the remaining target. Red shows how far the portion would go over the target. Grey identifies missing values or targets. Every health status allows logging.
- The checks use the selected diary date and refresh when the portion changes. **Why?** shows the logged and projected totals, condition guidance, and source links.
- Under **Digestive tolerance**, **Mark as a trigger** saves a personal mark immediately for that specific food. **Remove trigger mark** clears it. The mark is stored locally in the diary database.

## Profile and guidance

- The optional health profile adds cardiovascular health and cholesterol, and diabetes and blood sugar. The existing fatty liver and digestive guidance is expanded. Kidney stone guidance distinguishes calcium oxalate, calcium phosphate, uric acid, cystine, other, and unknown stone types.
- Personal daily targets include sodium, saturated fat, calcium, and an optional total carbohydrate budget. Diabetes guidance shows total carbohydrate and total sugar separately. The cardiovascular profile shows dietary cholesterol and the shared sodium and saturated fat comparisons.
- The diary summary highlights possible trade-offs between enabled conditions. Examples include nuts and spinach for people with confirmed calcium oxalate stones who also enable heart health or diabetes guidance, and fibre-rich foods when digestive tolerance is a concern. Portion guidance uses the food name to flag mentions of relevant ingredients for calcium oxalate stones. The food name may differ from the ingredient list.
- A daily nutrient total is unknown when any entry lacks that amount. An empty diary date shows educational guidance without numeric food totals. Oxalate, purine, and added-sugar measurements are unavailable in the catalog. Oxalate and purine tracking is planned for v0.6.1.
- Profile settings are stored locally alongside the diary in `health-profile.json`. Existing selections and targets carry forward. The added conditions are opt-in.

## References

The app links to these references from the relevant guidance and from the **References** tab.

- Fatty liver and kidney stones. [NIDDK fatty liver nutrition](https://www.niddk.nih.gov/health-information/liver-disease/nafld-nash/eating-diet-nutrition) · [NIDDK nutrition for kidney stones](https://www.niddk.nih.gov/health-information/urologic-diseases/kidney-stones/eating-diet-nutrition)
- Cardiovascular health and cholesterol. [American Heart Association 2026 dietary guidance](https://professional.heart.org/en/science-news/2026-dietary-guidance-to-improve-cardiovascular-health/top-things-to-know) · [American Heart Association high cholesterol guidance](https://www.heart.org/en/health-topics/cholesterol/prevention-and-treatment-of-high-cholesterol-hyperlipidemia/)
- Diabetes and digestive tolerance. [CDC diabetes meal planning](https://www.cdc.gov/diabetes/healthy-eating/diabetes-meal-planning.html) · [NIDDK diet and digestive gas](https://www.niddk.nih.gov/health-information/digestive-diseases/gas-digestive-tract/eating-diet-nutrition)

## Windows smoke test

1. Open **Tools → Health Advisor** with a new profile. Choose cardiovascular health or diabetes and confirm the independent opt-in. Enter a blank, invalid, then positive budget and check the Save button. Try **Cancel** before saving. Reopen and verify saved choices and stone type.
2. Enable cardiovascular health, diabetes, digestive tolerance, and calcium oxalate stones. The diary summary shows all three trade-offs and their sources. Select an empty date and confirm it has no food totals. Use a saved entry with an unknown nutrient amount to check the daily summary.
3. Select an almond or spinach food and click **Review health guidance…**. Confirm the relevant trade-off and the quantity used. Change the stone type to **Unknown** and confirm the ingredient flag clears.
4. Open **Add Food** on a diary date that has logged food. Change the portion and confirm the statuses and remaining amounts refresh. Open **Why?** to verify the figures and sources. Check that invalid quantities hide the checks and disable the confirmation button. Add a portion that shows red and confirm the diary saves it.
5. Use **Mark as a trigger**, cancel the Add Food dialog, and reopen it. Confirm the mark appears and can be removed.
6. Check the add and edit dialogs, profile, summary, and reference links in the light and dark themes. Resize the advisor and confirm **Save profile** and **Cancel** remain visible.
