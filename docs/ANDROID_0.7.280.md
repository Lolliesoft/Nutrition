# CalorieContext v0.7.280 · Advisor insights

This release combines v0.7.271–280 in one update for each platform. Each review is calculated on the device from the open diary.

## Install and open

Back up your diary before testing. On a Galaxy, install the **ARM64-Phone** package over the previous test build. Keep the existing app installed. Use the **x86_64-Emulator** build for a matching emulator or the combined **Release-Test** package for both architectures. On Windows, extract the x64 ZIP into its own folder and run **CalorieContext.exe** with the .NET 10 Desktop Runtime installed.

Select a day in the diary, then open **Health → Health Advisor → Advisor insights** on Android or **Tools → Advisor insights** on Windows. The selected day ends both history views and starts the planning view.

## What changed

| Version | What to try |
| --- | --- |
| .271 | Open Advisor insights. Use Daily targets or Advisor checks to select a numeric nutrient goal or limit. |
| .272 | Compare a 7-day or 30-day period with the preceding period of the same length. |
| .273 | Select a day in the calendar. Inspect its totals, individual meals and recorded portions. |
| .274 | Check how often a target was missed and by how much. Compare weekdays and weekends when both have enough complete days. |
| .275 | Choose a recurring food to compare dates with and without that food. Repeated servings on one day count once. |
| .276 | Open Gaps on Android or Missing amounts on Windows. Review the specific portion before entering a missing value. |
| .277 | Open Plans on Android or Planned meals on Windows. Look ahead across the selected date and six more dates. |
| .278 | Compare a new overage with one already present in logged food. Android also offers the existing Advisor check details for planned foods. |
| .279 | Preview a text summary. Copy it only if you want the review on your clipboard. |
| .280 | Verify the same recorded data after upgrade or restore. The app rebuilds the review without a separate insights database. |

## Read the calendar

**✓** means the logged total is within a limit or meets a goal. **!** marks a value over a limit or below a goal. A known subtotal that already exceeds a limit still earns an **!**. Open the date to see which values are missing. **?** means the result is incomplete. **–** means no food was logged.

A complete date has a reported amount for every logged portion for that check. It does not establish that every meal was actually recorded. The app counts an explicit zero as data. With a per-meal check, any meal over the limit flags the date, and multiple such meals still count as one date. All logged meals must have complete values for the date to enter the rate.

For example, five complete dates with two over the limit give **2/5**. If the previous period had one of four dates over, the rate changed from 25% to 40%, an increase of **15 percentage points**. Incomplete dates appear separately. Comparisons require two complete dates in each group. A nutrient shortfall or overage is averaged only across complete dates outside the selected target, or the meals outside a per-meal limit on those dates.

The comparisons apply today's settings to both periods. Equal personal and Advisor targets share a check. Conflicting numeric targets appear separately with an explanation. Settings remain unchanged until you edit them. Food comparisons group matching names without regard to case. Different products with the same displayed name may be grouped together. The patterns describe recorded foods. They do not establish causes or provide medical guidance.

## Test a change

1. Open a day with a missing nutrient. Select **Gaps** or **Missing amounts** and choose the food. Compare the portion with your source. Leave it blank if you cannot verify the value.
2. If you enter a correction, return to the review. The day should count toward that nutrient when all its values are present. Other missing amounts should remain visible.
3. Select a date with a draft meal. Open **Plans** or **Planned meals** and compare the logged amount with the projection. Only meal groups with drafts are included for per-meal checks. Numeric totals never treat a missing value as zero.
4. Edit the draft in Meal plan and revisit the same date. The projection should update. The draft stays out of the history until logged. On Android, use the Advisor button on the planned date for configured label, care plan and marked-food checks.
5. Preview the summary. It contains the dates of the period, nutrient checks, settings, counts and available comparisons. It omits food names, individual entries, plans, profile details and notes. Copying is optional and places the text on the system clipboard.
6. To test restore, use a separate test installation with a backup. Select the same date and period, then compare goals, corrections, flagged foods and drafts. There is no new sync field and no change to the backup format.
