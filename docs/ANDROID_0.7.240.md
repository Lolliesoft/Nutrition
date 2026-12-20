# CalorieContext v0.7.231–240 · Nutrient goals in the diary

Back up your diary before installing a test build. On Android install the v0.7.240 ARM64 phone APK over v0.7.230. On Windows close the previous build, extract the entire x64 ZIP to a new folder and open CalorieContext.exe. Windows uses the .NET 10 Desktop Runtime for x64.

## Start on Android

1. Open **Dashboard → Nutrients**. If you already track nutrients, tap the sliders by the nutrition tabs to open **Diary nutrients**.
2. Choose **Daily goals and limits**. Select a nutrient and enter a daily minimum or upper limit using its displayed unit. Tap **Save target**. Repeat for any other nutrients you want to track. Your existing targets from Reports already apply here.
3. Go back and select up to three nutrients for the dashboard or tap **Use my first three targets**. Tap **Save nutrients** and select **Nutrients**. You can also follow a nutrient without setting a goal.
4. Tap a nutrient to see the selected day, the amount left or over, and each meal and food contributing to that total. **Edit daily target** opens the selected nutrient. Targets apply across dates and are independent of calorie plans, macro targets and Health Advisor.
5. Add a planned dinner. Switch between **Consumed** for food logged and **Projected** for logged food plus the remaining plan. Open a nutrient again and find the dinner marked **Planned**. Logging that planned dinner should move it to **Consumed** exactly once. Meal summaries in the diary list describe logged foods. The projected detail includes both kinds.

## Check the math

For an example with a daily limit of 1,800 mg, log two portions with 310 mg and 920 mg of sodium. The day has 1,230 mg and 570 mg left. Plan a further 660 mg. Projected should show 1,890 mg and 90 mg over the limit. These are sample numbers for testing.

Try a food with no value for one nutrient. Its known subtotal and count of portions with data remain visible. The app withholds a complete progress result and meal percentages for that nutrient. A recorded zero counts as data. Percentages require a positive, complete daily total.

## Review a portion on Android

- Open a food or edit an existing portion. The daily target card recalculates as you change the amount. Editing replaces the original contribution. A planned portion uses the projected day. Additional targets beyond the first three can be expanded.
- In **Compare foods**, change either portion. Both columns start from the same day. Each shows the result of choosing just that food. A common 100 g or 100 mL basis is available for compatible foods. Logging uses the portion selected above.
- For a complete day below a minimum, open that nutrient. **Food ideas** considers up to 600 earlier portions from the previous 90 days. It shows up to three distinct foods close to the gap, subject to the recorded limits, problem foods and Health Advisor checks. Tap an idea to review it before adding. Verify the ingredients and your restrictions.
- Open **Find alternatives** on an eligible logged or planned portion. A personal goal looks for a smaller shortfall or excess without introducing or increasing another excess. Results with missing limit values are skipped. Recheck the portion and any warnings before confirming. If the target is already met, select a different comparison.
- Open a saved recipe with a contribution to an unmet minimum. **Explore recipe servings** compares quarter servings from ¼ through 4. Choose a goal and preview the closest portion that improves the gap and fits your known personal limits. If the needed data is missing or no portion fits, enter a portion manually. A preview does not save or change the recipe.

## Windows and backups

Open **Nutrient goals** in the Windows diary. Use **Goals & corrections** to configure daily targets. Select a goal to see contributions by meal and switch to **Projected** when the day has planned portions. Check the target previews in **Add Food** and **Compare Foods**. The dashboard food ideas, goal-based swaps and serving explorer described above are Android features.

The existing local backup includes your targets and saved corrections. Restore only into a spare diary when testing. For a manual transfer between platforms, open **Goals & corrections**, choose **Windows transfer** on Android or **Android transfer** on Windows, and review the encrypted **.ccreports** file before replacing settings. Transfer diary entries separately. Recheck your three dashboard choices on Android after importing settings. There is no background upload.
