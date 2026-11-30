# v0.3.2 — Calorie budget

- Independent calorie budget panel placed immediately above the other daily targets. The bar clamps to 100%, turns red when over budget, and displays remaining or excess Calories. With no target or unknown nutrition it shows a subdued bar and explanatory status.
- Changed visible kcal labels to Calories (including Calories/min for custom exercises). No numeric changes; 1 food Calorie = 1 kilocalorie.
- Kept gross dietary intake as the calorie budget basis, with exercise and net intake separately reported.
- No database schema, catalog, or storage location changes.

## Windows smoke test

1. Open v0.3.2 and confirm prior diary items, targets and ribbon navigation remain available.
2. Set a calorie target, log food, check the separate budget panel and verify other targets update.
3. For 2000 Calories target: 1500 consumed displays 500 left; 2000 consumed displays 0 left; 2200 consumed displays 200 over and a red bar.
4. Clear the calorie target and verify the panel still shows consumed Calories and an unset-target message. Change dates, edit/delete foods, and verify updates.
5. Search for food, drag into a meal and check the serving preview, meal subtotal and calorie column. Log an exercise and verify Calories labels and unchanged values. Exercise does not subtract from the food budget.
6. Verify display at your usual window size; no Windows runtime test was possible in the build environment.
