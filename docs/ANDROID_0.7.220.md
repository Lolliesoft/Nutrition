# CalorieContext v0.7.212–220 · Diary corrections and nutrient reports

Install the ARM64 test APK over v0.7.211 on a compatible phone. On Windows, close the older build, extract the entire x64 ZIP into its own folder and launch CalorieContext.exe. The Windows build uses the .NET 10 Desktop Runtime for x64. Both builds use the existing local diary. Back up the diary before testing bulk edits.

## Where to start

- **Android** · Open **Progress → Targets → Monthly nutrition**.
- **Windows** · Open **Tools → Target calendar → Monthly**.

Select a month or use **Compare dates** for two custom periods of up to 366 days each. The **Selected** and **Comparison** choices apply to each report separately.

## Correct a logged portion

1. Open **Quality**, then select a missing count. In **Missing data**, select a nutrient such as sodium and choose **Add Sodium** for one food. To change a known amount, open the food in the Android diary or right-click its Windows diary row and choose **Correct nutrients**.
2. Enter the amount for the **whole portion shown**, in the displayed units. Only enter zero if it is a known zero. If you do not have a reliable value, leave it missing and go back.
3. **Review correction** shows the old and new amounts. Optionally look for earlier matching portions. Check only the earlier entries you want to update. The original entry is always included. **Save correction** marks the nutrient as **User corrected**.
4. **Undo correction** reverses the whole operation while the confirmation is open. Leaving that screen or starting another correction ends this undo opportunity. If a reviewed entry changes in the meantime, reopen and review it. The operation will not apply a partial batch.

Corrections affect only the selected diary entries. They leave the original catalog food, recipe, saved meal and future portions alone. The earlier-portion search uses the same food name, recorded portion, other amounts and matching stored details. It skips entries that already have the chosen value, different quantities, unspecified portions, the same day and later days. The latest 100 eligible matches are offered. The search can reach dates outside the displayed report.

## Reading the reports

- **Quality** ranks nutrients by missing portion count. Completeness is the percentage of days with food on which every portion reports that nutrient. No food on a date means that date is excluded. **Missing data** highlights up to three recurring gaps.
- **Top foods** ranks positive contributions and shows their shares of the known amount. Portions on incomplete days can contribute. Foods with the same name are grouped. Two products with the same displayed name can therefore share a row.
- **Trends** shows only complete days. Touch or drag the chart, click on Windows, or use the arrows to inspect a date. Missing dates stay blank. A recorded zero still counts. If you have an applicable daily limit enabled, **Health Advisor** counts complete days above the current limit. This compares against today's settings, even for past dates. Meal limits are excluded.
- **Averages**, **Nutrients** and the existing PDF use complete days for each nutrient independently. The interactive food lists and individual corrections stay out of the PDF.

## Testing transfers and backups

The reports support calories, protein, carbs, fat and 20 more nutrients, including vitamin C, vitamin B12, total folate, copper and manganese. Older entries without those values remain incomplete until corrected. Update **both** apps before exchanging a diary. Transfers carrying the extra fields or correction markers use diary format 11. Earlier readers require an update. The new builds still read older transfers.

For a round trip, back up each device, correct one portion on the phone, export an encrypted diary covering that day, then review and import it on Windows. Verify the amount, serving and correction marker. Repeat in the other direction with a different nutrient. Reopen the report after each import. Restoring a backup restores the saved entries and their correction markers. The one-step undo is local to the open confirmation.
