# CalorieContext v0.7.250 · Nutrition review

The Android and Windows test builds include v0.7.241–250. The review uses the food, plans and settings in the open diary. It works offline. You can review a day without changing any entries or targets.

## Try it on your device

Back up your diary first. For a Galaxy, install the **ARM64-Phone** APK over the existing test build. Keep the current app installed. If Android reports an incompatible signature, stop and check your backup before changing installations. The **x86_64-Emulator** package is for an x64 Android emulator. On Windows, extract the full **Windows-x64** ZIP into a fresh folder and open **CalorieContext.exe** with the .NET 10 Desktop Runtime for x64 installed.

1. Select a date with logged food. Open **Health → Health Advisor → Nutrition review** on Android, or **Tools → Nutrition review** on Windows.
2. If the review is empty, choose **Daily targets** to set an optional nutrient goal or limit. **Advisor checks** opens the existing Health Advisor. A numeric check needs both an enabled setting and a value. The existing care, label and allergy checks remain in Health Advisor.
3. Compare **Consumed** with **Projected**. Projected adds the remaining plan for the selected day. It is unavailable without planned food. Logging a planned meal should move it to Consumed exactly once.
4. On Android tap **Details**. On Windows select a check on the left. See which meals and individual portions contributed to the result. For carbs per meal, open a meal to see its own total. A daily carb budget and a meal budget are separate checks.
5. Try **7 days** and **30 days**. Open a date, then select **Open diary** to return to the actual entries. Check that switching back to **Day** starts with Consumed.

## Check the numbers

These are fictional values for testing. For a personal sodium limit of 1,800 mg and an enabled Advisor value of 1,700 mg, log 310 mg at breakfast and 920 mg at lunch. Consumed should be 1,230 mg, with 570 mg and 470 mg left respectively. A remaining plan of 660 mg makes Projected 1,890 mg, which is 90 mg over one limit and 190 mg over the other.

- Equal checks with the same direction appear once as **Personal + Advisor**. Different limits, different goals or a minimum above a maximum show **Check settings**. A compatible minimum and maximum can coexist. Opening the review never changes either value.
- A measured zero counts. A missing value makes the total incomplete. If the known amount alone exceeds the limit, the review can still show that. Open the affected day and check the label for the recorded portion. Use **Enter … for this portion** on a logged item, review the existing correction form and save. Edit planned portions in the meal planner. Going back reloads the review.
- Both history windows end on the selected date. Only complete logged totals count toward the average and the fraction meeting a goal. A complete total means every logged portion has a value for that nutrient. It does not establish that every meal was logged. Each meal counts separately for meal limits. Plans and dates without food are excluded.
- The comparison uses the immediately preceding period of the same length and requires at least two complete totals on each side. All dates use the current settings. The largest meal share and the top food use complete totals outside the goal or limit, or all complete totals if none are outside. These describe contributions to the recorded amounts.
- On Android, when exploring a personal goal, food ideas, goal-based swaps and recipe portion previews also check enabled numeric daily Advisor limits. A swap may reduce an existing excess. Always review the actual portion and food details before saving.

## Backup and privacy

The review is calculated locally when you open it. It adds no service, permissions, backup format or automatic target changes. An Android backup restores the inputs, including goals, checks, remaining plans and corrected portions. Reopen the same date to compare the results after restore. Windows uses its own active profile. A transfer of report settings alone does not transfer the Health Advisor profile.

## Changes in this series

| Version | Change |
| --- | --- |
| 0.7.241 | Health Advisor entry and daily review |
| 0.7.242 | Consumed and projected checks using the remaining plan |
| 0.7.243 | Personal and Advisor settings comparison, including per-meal limits |
| 0.7.244 | Missing portions and direct access to the correction form |
| 0.7.245 | 7-day and 30-day summaries with previous-period comparisons |
| 0.7.246 | Meal contributions and recurring foods |
| 0.7.247 | Date and portion drill-down with a return to the diary |
| 0.7.248 | Daily Advisor limits in Android food ideas, swaps and recipe sizing |
| 0.7.249 | Windows review with shared arithmetic and profile-specific checks |
| 0.7.250 | Integration checks, backup coverage and test packages |
