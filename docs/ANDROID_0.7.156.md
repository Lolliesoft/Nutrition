# CalorieContext for Android · v0.7.156

This cumulative build contains v0.7.151 through v0.7.156. The application ID is `com.lolliesoft.caloriecontext` and the Android version code is 157.

## Update a Samsung Galaxy

1. Open **Settings → Export Android backup** on your existing installation. Keep the verified ZIP outside the app.
2. Copy **CalorieContext_v0.7.156_Android-ARM64-Phone.apk** to the phone. In My Files, tap it and choose **Update**. If Android refuses an update, keep the existing installation to protect your diary.
3. Check an earlier date and a favourite food. You only need the ARM64 APK. The x86_64 and universal test builds are alternatives.

## Try the six updates

### v0.7.151 · Repeat a meal

Tap **+** next to a meal on the Dashboard. If you logged that meal on an earlier date, choose **Repeat last**. When the previous calendar day was empty, the shortcut finds the most recent earlier meal. **Add food** still opens the search page. You can also start from **Foods → Meal history**.

- **Recent** browses individual dates. **Frequent** finds the same combination in the same meal at least twice within the 90 days ending on the date shown. Order and amounts can differ. The most recent example supplies the starting amounts.
- Uncheck any food to omit it. Tap a portion and try changing 100 g to 150 g. The summary below shows the selected foods, including the nutrients chosen on your Dashboard. A dash indicates an unavailable amount.
- Choose the destination meal, review the date, duplicates and any Advisor alerts, then confirm. The original stays unchanged. Repeat uses recorded nutrition, so changing a recipe later does not change the earlier meal.

### v0.7.152 · Manage foods together

Open **Dashboard → ••• → Manage foods**. The **+** menu for a populated meal can also open Manage foods with its items selected. Select entries across meals and choose a destination for **Move** or **Copy**. Delete only affects the selected logged foods. It ignores the destination.

Move retains each food’s transfer identity. Copy creates new entries. The operation leaves plans, pantry stock, medication logs and notes alone. Moving a food to its existing date and meal requires deselecting it first.

For a test, copy two items to another day. Use **Undo** on the original Dashboard date and verify that the copies disappeared together. The Dashboard offers one session-only Undo for the latest batch or Dashboard repeat. Editing an affected row can prevent Undo. Changes to previously logged plans or scanned foods can also invalidate their separate undo actions.

### v0.7.153 · Personal portions

Tap the serving amount on an eligible Foods result. Save a named portion, then choose **New portion** to add another. Try “Small” and “Large”. Tap a saved size to make it the default for that food and source. A check mark identifies the current default.

Save up to 12 names per food. **Use last logged portion** switches to the previous logging behaviour while keeping your library. **Edit or remove** manages individual names and amounts. If a serving definition changes, review the amount against the new label. Grams require an available weight.

### v0.7.154 · Progress charts

In **Progress → Compare**, choose a measure and period, then tap **Pin**. Go back to **Overview**. Tap the chart to reopen the comparison or choose **Arrange** to reorder or remove pins and reorder weekly charts. Up to six comparisons can be pinned, including two periods for the same measure.

Each comparison ends on the selected date and uses the preceding period of equal length. Choose 7, 14, 30, 90, 180 or 365 days. Long charts group the bars for readability. Scroll to **Days side by side** to see individual dates, including the year when the two dates fall in different years. The averages include only days with complete totals for the selected nutrient. A recorded zero counts. Missing days and partial totals stay out of the average.

### v0.7.155 · Health Connect

1. Sync your Forerunner in Garmin Connect. In **Health → Health Connect**, select Garmin Connect if it appears and open **Check connection**.
2. Compare the dates and values against what Garmin shared with Health Connect. Use **Manage** to review permissions. Return and tap **Check again**.
3. If a reading is missing, go back to Health Connect, switch to **All sources** and repeat the check. Review which app supplied the value and check source priority in Android settings.

The check searches the last 28 local dates using existing read permissions. Point readings can include the recorded time. Aggregated steps, calories, sleep and heart rate show the last available day’s result. “Checked” is the app’s read time. A watch sync time cannot be inferred from it. The check distinguishes zero, no reading, permission off and read failure. It does not save readings or import workouts.

### v0.7.156 · Health at a glance

Choose a date in **Health**. Tap a summary to open the relevant detail. The rows reflect current Advisor checks on that day’s logged foods, saved biometrics, scheduled events including recurring appointments, logged medications and supplements, and activity check-ins. Live watch data stays separate. A scheduled event does not imply a medication was taken.

Use **Health → Arrange** to hide or reorder the summaries. You can hide every row and still reach the original Health tools. The changes do not edit your records or reminders.

## Backup and verification

Android backups contain your portion library, chart pins and layout choices. Windows diary exchange retains its existing format. Health Connect permissions and live readings stay on the device. Export a fresh Android backup after customizing the app.

Run `dotnet run --project tests/DiaryReports.Tests -c Release` for the regression suite. The new coverage is in [MobileRepeatAndHealthChecks.cs](../tests/DiaryReports.Tests/MobileRepeatAndHealthChecks.cs). Follow the [packaging guide](ANDROID_BRANDED_CATALOG.md) to produce the three signed APKs.
