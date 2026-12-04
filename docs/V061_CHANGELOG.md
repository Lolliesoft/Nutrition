# CalorieContext v0.6.1 — Serving warnings, oxalates, and Problem Foods

## Serving warnings

- The **Health checks** section in Add Food starts collapsed. Expand it to see each condition and its **Why?** details. The collapsed header shows the strongest FDA warning, personal target overages, and any problem-food mark.
- Add Food warns at **460 mg sodium**, **4 g saturated fat**, or **10 g added sugar** in the portion being logged. Each is 20% of the FDA Daily Value. A portion can show a serving warning and fit your personal daily target at the same time. The warnings update with the serving or quantity and still allow logging. [FDA Nutrition Facts guidance](https://www.fda.gov/food/nutrition-facts-label/how-understand-and-use-nutrition-facts-label)
- Use **Food label…** on a food’s menu to enter added sugars from the package and its ingredient list. Use the package serving amount in the listed unit. For a matching U.S. Coca-Cola Original 12 fl oz package with a supported barcode and millilitre basis, CalorieContext can use the published label. Unlabelled legacy entries show added sugar as unknown until you enter it. [U.S. Coca-Cola Original can label](https://eatingsmartbeingactive.colostate.edu/wp-content/uploads/2023/08/12-oz-can-1.pdf#page=2)

## Oxalates

- The starter data covers ten food and preparation combinations across spinach, rhubarb stalks, beets, broccoli, carrots, and parsnips. The app scales the study estimate to the portion when a plain catalog food and preparation match. **View food details…**, **Add Food**, and **Health Advisor** show the estimate and source where available. [Savage et al., Table 2](https://doi.org/10.1006/jfca.2000.0879)
- For the calcium oxalate profile, the app can flag a relevant ingredient in a saved ingredient list or a mention in the food name. The amount stays unknown for unmatched products and mixed foods. [NIDDK kidney stone nutrition](https://www.niddk.nih.gov/health-information/urologic-diseases/kidney-stones/eating-diet-nutrition)
- The diary summary shows the estimated subtotal and how many entries contribute. The optional diary and print columns show an amount for each covered entry. Added sugar and estimated oxalate amounts are saved with new entries and carry through serving edits, copied days, and saved meals.

## Health profiles and Problem Foods

- **High blood pressure** shows sodium against your configured target and links to DASH guidance. **Acid reflux** and **lactose intolerance** use available ingredient information to prompt a review. Tolerance varies by person and portion. [NHLBI DASH research](https://www.nhlbi.nih.gov/health/dash/health-benefits) · [NIDDK reflux guidance](https://www.niddk.nih.gov/health-information/digestive-diseases/acid-reflux-ger-gerd-adults/eating-diet-nutrition) · [NIDDK lactose intolerance guidance](https://www.niddk.nih.gov/health-information/digestive-diseases/lactose-intolerance/eating-diet-nutrition)
- **Problem Foods** is a searchable local library. Mark or remove a food from its menu or from the tolerance check in Add Food. Previous digestive trigger marks appear in the list. An unavailable catalog match can still be removed.

## Windows smoke test

1. Enter 39 g added sugar for a 355 mL label serving of regular cola. Log that amount on a date with room in the carb budget and verify **High added sugar** and **Within carb target**. Halve the serving and check the updated amounts.
2. Add a weighed portion of raw and boiled spinach and check their distinct estimates and study links. Add a food with an unknown amount and confirm the diary summary counts only the entries with estimates. Copy a day and reuse a saved meal to verify the stored estimates carry forward.
3. Enable high blood pressure, reflux, and lactose intolerance. Check the sodium comparison and test an ingredient list with caffeine or milk. Check blank data and a plant-based milk such as oat milk.
4. Open **Problem Foods** from the ribbon and View menu. Test previous marks, search, add and remove actions, and retaining marks after cancelling the Add Food dialog.
