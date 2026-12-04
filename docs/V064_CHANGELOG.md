# CalorieContext v0.6.4 — Added-sugar ingredient alerts

- **Health checks** shows a yellow review alert when a food lists high-fructose corn syrup and its added-sugar amount is unavailable. The alert appears in drag-to-diary and **Add to diary** with or without an enabled health profile.
- **Why?** shows the ingredient match, the product record, and the FDA benchmark of 10 g of added sugars per portion for the high warning. The Nutrition Facts amount stays unknown until a label supplies it. Use **Food label…** to record the package amount. The high warning recalculates as the serving or quantity changes. [FDA added sugars guidance](https://www.fda.gov/food/nutrition-facts-label/added-sugars-nutrition-facts-label)
- To highlight high-fructose corn syrup on labels with reported added-sugar amounts, use **Health Advisor → Food safety → High-fructose corn syrup when added sugars are reported**.

To reproduce the original example, search for **Coca-Cola, Classic**, select the USDA record **COCA-COLA: CLASSIC COLA, CLASSIC** published **2020-06-26**, and drag one **100 g** serving into a diary meal. Look for **High-fructose corn syrup listed · Added sugar amount unknown** in the collapsed **Health checks** section.
