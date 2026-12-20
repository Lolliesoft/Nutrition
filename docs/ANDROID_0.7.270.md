# CalorieContext v0.7.270 · Plan, prep and shop

The Android and Windows test builds include iterations v0.7.261–270. All estimates use your local diary and prices. No account or store connection is required.

## Install

Back up your diary first. Install **ARM64-Phone** over the earlier Galaxy test build, keeping the app installed. Use **x86_64-Emulator** for a matching Android emulator or **Release-Test** for the combined package. On Windows, extract the x64 ZIP to a separate folder and start **CalorieContext.exe** with the .NET 10 desktop runtime installed.

## Plan a week on Android

1. On **Dashboard**, choose **Meal plan**. Open a week with unfilled meals, then **Plan my week → Planning preferences**. Save recipes in your library if there are no suggestions yet.
2. Pick a date, set **Workout** or **Rest** and choose a meal focus. Try another date before applying. An exercise logged on at least two of the previous four matching weekdays can appear as an optional shortcut. Only workouts in the diary count, including imported watch sessions. Apply to save the date choices and regenerate the preview.
3. Turn on **Favor familiar recipes** to give extra weight to recipes logged for that meal in the previous 28 completed days. Workout and rest days use the matching subset. A day without logged exercise counts as a rest day for this comparison. It can also reflect incomplete logging.
4. **Use personal nutrient goals** considers the goals and limits you entered. Protein or carb focus emphasizes an existing gram target. The planner leaves profile targets, exercise records and logged meals unchanged. Missing nutrient amounts stay unknown. Check the day totals and Health Advisor before saving.
5. Choose **Review ingredients** on a suggested recipe. Select an ingredient and review the alternative, including available Health Advisor checks. An accepted swap locks the meal. Use **Restore original recipe** to undo it before saving. The modified meal is saved as separate ingredients, keeping your library recipe intact.
6. Lock a suggestion or an open slot and choose **Regenerate**. Check **Week preview** and **Save to draft**. Preferences persist independently of the draft. Saving a draft does not log food.

## Prep and leftovers

- **Meal planner → Batch cooking** groups saved draft servings of each recipe. Check the date breakdown and scaled ingredient amounts. A missing recipe or changed portion can require review. Meals saved as separate ingredients and reserved leftovers are excluded.
- **Review and cook** opens the existing cooking screen. Review stock and confirm before deducting ingredients. Cooking leaves draft and diary entries alone.
- Enable **Plan available leftovers** to offer up to one free serving at lunch or dinner, within the batch dates. Existing reservations and locked suggestions take priority. Some ingredient checks prevent automatic suggestions when the batch lacks detail. Review the batch yourself.
- Previewing leaves stock unchanged. Saving a leftover draft reserves the portion. Removing that draft releases it. Try changing a batch or plan before saving a second preview to confirm stale changes are rejected.

## Estimate the shopping list

1. In **Meal planner → Shopping list**, update from the saved draft if prompted. Apply any pantry adjustments before pricing. Select **To buy → Prices & packs**. The estimate covers the whole remaining list, regardless of a search filter. Purchased and already-owned items are excluded.
2. Use the displayed unit for both sizes. For 1,100 g of rice, try 500 g for 2.65 and 750 g for 3.70. The result should be one of each, 1,250 g for 6.35 with 150 g extra. Without prices the planner minimizes excess. With prices it minimizes cost, then excess, then pack count. Leave both prices blank or enter both. Zero means free.
3. **Save prices & sizes** stores defaults for the same name and unit. Clear the fields and save to remove them. **Use purchase amount** updates one shopping row after confirmation. When several rows are grouped, edit them separately on the list. Neither action changes a recipe.
4. The subtotal counts priced items only. Review unknown quantities, missing prices and unusually large amounts separately. Use one currency across devices. There is no conversion, live price lookup, checkout, tax or discount calculation.

## Check the Windows handoff

On Android, choose **Share for Windows → Save file** to store a verified copy in a folder you choose, or **Choose app** to open the system share picker. Copy the resulting **.ccshop.json** file to your PC. The file contains week dates, names, quantities, units, package sizes and prices in plain text. It omits your health records and diary history. Share only with an intended recipient.

On Windows, open **Meal planner → Weekly groceries**. **Windows draft** uses seven days from the selected plan date. Matching names and serving units are combined. Prepared dishes remain as recorded. Select an item to edit local package defaults, or use **Open Android list** to review the phone’s remaining shopping list and prices. Android files open read-only. Use **Copy shopping list** for a plain-text copy.

## Check backup and restore

Export a full Android backup after setting up preferences, package sizes and reservations. Restore it to a separate test diary, then revisit the same dates and units. Verify the preferences, purchased state, draft servings, leftover reservations and prices. A shopping file is for reviewing groceries only. Use the full Android backup to recover the diary.
