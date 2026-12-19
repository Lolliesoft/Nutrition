# CalorieContext for Android v0.7.171–176

## Update your Galaxy

Save a current ZIP with **Settings → Export Android backup** outside the app. Open the v0.7.176 **ARM64-Phone** APK and select **Update**. If Android rejects the update, keep your installed app and diary in place.

## v0.7.171 · Explore a week

Open **Progress → Weekly report** or use the **Weekly recap** Dashboard shortcut. Tap **Protein** in the recap. Check how each day compares with its target, then tap a date to open its diary. You can also expand other averages and the saved workout total.

Each average counts only days with a complete value for that measurement. A reported zero counts. A missing or partial value leaves the day out of the average. Goal counts require both a complete measurement and a target on that date. Calories count days at or below the target. The other daily goals count days at or above it. Workout minutes and sessions are totals from saved workouts.

## v0.7.172 · Choose your week

Tap the **date range** between the arrows in **Progress**. Choose **Rolling 7 days** (the default), **Monday to Sunday** or **Sunday to Saturday**. Rolling weeks end on the selected date. Calendar weeks contain that date and can include upcoming days. Check the dates in the weekly report and Goal calendar.

An optional **Weekly recap** reminder in **Settings → Notifications** opens the most recently completed week as of the reminder. For example, a Wednesday reminder with Monday selected covers the preceding Monday through Sunday. Rolling reminders cover the seven days ending the day before the reminder.

## v0.7.173 · Compare two completed weeks

Open **Progress → Weekly report → Compare weeks**. Use the date pickers for Week A and Week B. Choose two completed weeks with A before B and no overlap. Check the date ranges and coverage for each column. Percentages show the change from A to B. A missing baseline or a rise from zero has no percentage.

To include watch readings, sync your watch to Garmin Connect or your watch app, then check **Health → Health Connect**. Confirm read access and the selected source. If automatic refresh is off, use the read button in the review. The app can use live readings from the most recent 28 days. Earlier dates have no connected readings. Sleep belongs to the day you woke up.

## v0.7.174 · Review a month

Open **Progress → Weekly report → Monthly review**. Use the arrows or pick a date. The current month runs through today. Previous months include every date in the month. Expand a measure to inspect individual dates. The workout summary counts weeks with at least one saved workout, including partial weeks at the edges of the month. In rolling mode the blocks start on the first of the month.

## v0.7.175 · Choose what goes into a PDF

Open a weekly or monthly review, tap **Save PDF…** and check the switches. Food and nutrition and water start selected. Choose saved workouts or available Health Connect readings if you want those in the file. The weekly report also offers weight and applicable health logs. Tap **Save PDF** and choose a location. Anyone with the file can read the included information.

For a quick privacy check, export the same report twice, first with only water selected and then with workouts added. Compare the files before sharing.

## v0.7.176 · Plan next week

1. Open **Progress → Weekly report → Plan next week**. Check the proposed dates. Rolling mode starts tomorrow. Calendar mode starts on the next selected week boundary.
2. Choose a temporary daily water target, calories and macros, or both. When changing nutrition, review every field. A blank target in that group is off for the planned week.
3. Tap **Save week targets** and confirm. Open a day in that week on the Dashboard and check the targets. Compare with a day after the seven days end. Your Profile targets resume automatically.
4. To edit or remove a scheduled plan before it begins, reopen **Plan next week**. Changing the week preference preserves the saved dates. **Schedule activity goals** opens the separate dated activity, sleep and workout settings. Those goals continue until you change them.

Android backups include the week preference and temporary target dates and values. Live readings and permissions stay with Health Connect. The phone keeps its own notification settings.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The recap checks cover calendar boundaries, completed weeks, coverage, percentages, workout totals, PDF sections, temporary targets, cancellation and Android backup validation. For a phone check, compare a recent day of steps and sleep with the same source in Health Connect and exercise the section switches before exporting.
