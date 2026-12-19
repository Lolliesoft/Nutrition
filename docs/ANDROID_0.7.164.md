# CalorieContext for Android v0.7.164

This update includes all six iterations from v0.7.159 to v0.7.164. Install one APK.

## Update a Samsung Galaxy

1. In your current app, select **Settings → Export Android backup**. Save the ZIP outside the app.
2. Open the **ARM64-Phone** APK on your phone and choose **Update**. If Android refuses the update, keep the current app installed so you retain its local diary.
3. Open the same date you viewed before upgrading. Confirm the food, water, targets and pinned Health tiles. Sync Garmin Connect or your other fitness app before checking live readings.

## v0.7.159 · Choose your Dashboard readings

Under **Settings → Dashboard**, leave **Connected activity** on. Choose one to four readings. Tap a name to replace it, use the arrows to reorder and use **×** to remove a reading. Save the changes.

| Layout | What you see |
| --- | --- |
| Standard | Two columns with progress bars for configured goals |
| Compact | One row with short labels and values |
| Detailed | Seven days of history, changes from the previous day, goals and sources |

The available readings are steps, distance, active calories, sleep, average heart rate, resting heart rate and latest weight. Only permitted readings appear. The Dashboard needs automatic refresh and at least one available value. If it is empty, check access, the date and the selected source. A previous weigh-in shows its date. Hiding active calories leaves your optional activity adjustment setting intact.

## v0.7.160 · Add measurements to Health

In **Health → Arrange → Health Connect**, add blood pressure, blood glucose or latest body fat. Enable **7-day graphs** and **Change from previous day** if desired. Save the layout. Tap a tile to open history. Your source app must share that measurement with Health Connect.

Blood pressure changes show systolic and diastolic differences in that order. The small graph shows both values. The full chart plots systolic and lists both numbers. Body fat changes use percentage points (pp). A missing reading leaves a gap. A different contributing app on consecutive days is flagged as a source change.

## v0.7.161 · Use a watch and scale together

1. Open **Health Connect** from Health. Choose the default source for measurements and workouts.
2. Open **Sources by measurement**. For example, keep Garmin Connect for steps and choose your scale app for weight. Choose **All sources** on a particular measurement to use Health Connect’s combined results.
3. Tap **Save sources**. If automatic refresh is off, use **Sync now**. A missing measurement from a chosen app stays empty. To undo all overrides, choose **Use default for all**, then save.

The app looks for sources with shared records in the last 28 days. Device permissions, source choices and live readings stay on this phone. Dashboard layout and Health tile preferences travel in Android backups. An explicitly imported weight or workout becomes a regular diary check-in.

## v0.7.162 · Check a week of goals

Open **Progress → Goal calendar**. Select a date or a cell to see amounts and targets. The arrows show above or below target. An equals sign means exactly at target, a dash means missing or incomplete data and a dot means no goal. Comparing amounts is descriptive. Higher amounts are not always preferable.

Food and water use the saved targets for each date. Calories exclude activity adjustments. Steps, distance, active calories and sleep use the current goals in Profile and available Health Connect readings. Sleep follows the wake date. Missing days are excluded from the comparison count. **Open diary** takes you to the selected date.

## v0.7.163 · Explore personal patterns

In **Health → Personal insights**, choose 7, 14 or 28 days and tap **Find patterns**. The Health Connect switch controls whether permitted connected readings participate. Saved measurements take priority. Each group needs at least two matched days. A food comparison counts a name once per day, even when logged twice, and compares it with other days with food records. Sleep uses the preceding day’s food.

The other comparisons split the first measurement at its goal or median. **Compare these days** opens the paired chart. These are observations about the available records. They do not establish cause and effect.

## v0.7.164 · Review and export the week

Choose **Progress → Weekly report**. The review compares the selected seven days with the previous seven. It shows nutrition averages, water, weight and recorded health and activity where available. Saved measurements use the last reading on each day for each unit and context. For example, fasting and after-meal glucose stay separate. Connected activity is shown separately so recorded workouts and watch estimates stay distinct.

**Include health logs in PDF** and **Include connected data in PDF** start off. Water and weight retain their own switches. Review the selections before tapping **Save PDF**. The file contains the selected information and can be read by anyone you share it with.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The mobile checks include layout validation, old settings and Android backup round trips, provider filtering, paired blood pressure changes, historical goals, incomplete diary values, food-day matching and weekly comparisons. For a device smoke test, upgrade from v0.7.158, verify both layouts and data, then export once with optional data disabled and once with both sections selected.
