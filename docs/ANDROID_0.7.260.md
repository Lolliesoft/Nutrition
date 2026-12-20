# CalorieContext v0.7.260 · Workout vs. rest

These Android and Windows test builds include v0.7.251–260. The report uses the open diary. You can compare food and activity offline without connecting a watch.

## Install and open

Back up your diary before testing. On a Galaxy, install the **ARM64-Phone** APK over your earlier test build. Keep the existing app installed. If Android reports a signature mismatch, check the backup and installation before proceeding. Use the **x86_64-Emulator** APK on an x64 emulator. The combined **Release-Test** APK includes both architectures.

On Windows, extract the full **Windows-x64** ZIP to a new folder and run **CalorieContext.exe**. It uses the .NET 10 Desktop Runtime for x64 and your existing Windows diary.

1. Open **Progress → Overview → Workout vs. rest** on Android or **Tools → Workout vs. rest** on Windows.
2. Choose **7 days** or **30 days**. The period includes the end date. Android uses the end of the selected Progress week up to today. Use the arrows for another period. On Windows, choose the ending date.
3. Compare daily averages for energy, protein, carbs, fat and water. Numbers in parentheses count dates contributing to each average. Choose an exercise from **All workout types** to compare days with that exercise against rest days.
4. Pick a date under **Explore a day** on Android or **Diary dates** on Windows and choose **Open diary**. Check the original entries.

## Read the comparison

- A workout day has a saved exercise check-in. A manual entry and its linked Health Connect workout count as one session. Separate saved sessions each contribute their duration, even if their times overlap. A date counts once in a daily average.
- Rest means no saved workout. A watch reading alone does not create a workout. Confirm a watch workout in the existing workout import flow to include it offline.
- A day with running and walking appears in either type's comparison. When running is selected, the report uses running sessions for activity totals and the entire day's food and water. A walking-only day is excluded from that comparison.
- The report skips planned meals. Each nutrient needs a value on every logged portion that day. Zero is a value. A missing nutrient affects only its own average. Days without logged water do not contribute to the water average. Counts do not establish that every meal or drink was recorded.
- Session energy uses the saved workout's active energy when available, then the diary exercise's calorie value. It can include estimates. The report never adds that energy to a watch's daily total.

## Explore Android trends and Health Connect

**Trends** compares the current period with the immediately preceding period. The pulse figure averages the saved session means that exist. The energy rate divides known workout calories by the minutes of those same sessions. Bars compare that rate across workout dates. Weekly cards run backward from the selected end date. A 30-day window has four full weeks and a two-day remainder. Tap **Nutrition breakdown** for weekly workout and rest averages.

**Watch** is optional. Sync your watch to its companion app, let the app share readings with Health Connect and tap **Load watch data**. Daily steps, sleep, active energy and average pulse use the app's existing 28-day read window. In a 30-day report, the local entries still cover all 30 days. The comparison follows the dates returned for each daily reading. It does not assign a night's sleep to a particular workout.

To try the Forerunner 55, open **Manage sources → Sources by measurement → Prefer one app…**. Select Garmin Connect if it appears, review the measurements, then tap **Save sources**. Only supported measurements with read access change. Other choices stay in place. The existing **Use default for all** option clears custom measurement choices when saved. Workouts follow the default source. A connected app might supply only some readings. A dash means there was no usable value.

**Adjust** shows your calorie allowance rule history. Use **Activity goals** to review or change the rule. Changes apply the day they are saved, even if another activity goal starts later. The latest rule saved each day is retained. Dates before the first recorded rule show **No dated rule**. Existing installations can still use today's current rule.

Tap **Load watch data** to estimate extra calories from daily active energy. The estimate subtracts the included amount from whole active kcal and limits the result to the chosen maximum. It requires a calorie target and a valid reading. For example, 350 active kcal with 100 included and a 150 cap gives 150 extra. Estimates can change after a sync or source change. This page does not rewrite past targets or apply a second allowance.

## Windows transfers and backup

- During a Windows import, open the activity review. Switch a row between **Keep Windows** and **Use Android**. Verify the dates, additions, replacements, removals, incoming minutes and calorie coverage before confirming the import. Reimporting the same unchanged records should not duplicate them.
- The existing diary transfer carries activity names, durations and available diary energy. Android workout detail readings and live watch measurements stay outside that transfer. Consequently Windows session energy can differ. The activity report uses the entries saved on that computer.
- Android full backups retain saved workouts, confirmed workout details, water, diary portions, targets and dated allowance changes. The report rebuilds from those records. Temporary watch comparisons and phone source preferences stay out of the diary backup. Check permissions and sources on a new phone.
- For a safe restore test, use a spare profile or emulator. Import a test backup and compare the same dates, filters, and counts before and after restore. Check both a workout day and a day without a saved workout.
