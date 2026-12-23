# CalorieContext Android v0.7.360 · Build 361

## Edit an amount in the diary

1. Expand a meal on the Dashboard and tap the logged food. You can also hold the row and choose **Edit**.
2. Change **Servings** or **Portion (g)**. For a snack with 160 kcal per packet, moving from 1.5 to 2.5 servings changes this entry from 240 to 400 kcal. The day's total should rise by 160 kcal.
3. Review the calorie preview, macros and Nutrition Facts. Unknown values remain blank or show a dash. **Save entry** updates only this occurrence. Back leaves it unchanged.
4. Reopen the entry and check the new amount. Compare a second entry for the same food and the label in Foods. Both should be unchanged.

The calculation starts with the portion recorded in the diary. This also works if the source food has since changed. A gram conversion is available only when a serving weight is known. A manual food without a recorded unit starts at one serving for the original portion.

If you edited the serving description in an older build, check the **1 serving** line before changing the number. The old editor could save text such as “8 × 172 g” as one description while leaving the calories unchanged. If the description and nutrition disagree, log the correct quantity from the verified label and remove the inaccurate entry. The app keeps older entries as recorded because it cannot tell how much you ate from the text alone.

Use **Correct nutrients** to fix a recorded nutrient value. Save any change to the amount before opening corrections. Use **Edit manual details** for a manually entered food's name or description. To change the definition of a reusable food, edit it in Foods.

## Dashboard bars

Check **Macros** and **Nutrients** in both **Consumed** and **Projected**. Each bar turns red only above its own target. Exactly meeting a target keeps the usual colour. Lowering a portion below the target restores that colour. Missing nutrient data and unset targets do not trigger an over-target colour. There is no new warning or notification.

## Guided practice

Open **Settings → Help Centre → Diary edits & goals**. Choose a logged food, try the dashboard tabs, review daily target settings and explore celebration controls. These are live screens. Leave with Back if you are just practising. The temporary v0.7.359 test menu has been removed. Normal goal celebrations and their settings remain available.
