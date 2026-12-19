# CalorieContext for Android v0.7.166–170

## Update your Galaxy

On your phone, choose **Settings → Export Android backup** and save the ZIP outside the app. Open the v0.7.170 **ARM64-Phone** APK and select **Update**. If Android refuses the update, keep the existing installation. Uninstalling can erase your diary.

## v0.7.166 · Schedule weekly workout goals

1. Open **Profile → Activity & sleep goals** and choose the start date.
2. Under **Weekly workout goals**, enter exercise minutes, number of workouts and running distance in kilometres. Leave a field blank to turn off that goal.
3. Save the change. Check **Goal history** to review dated changes or cancel a scheduled change. Cancelling a date removes both the daily and the weekly changes scheduled for that date, if present.

Each seven-day report uses the workout goals in effect on the **last day** of the report. For example, if you change from 120 to 150 minutes on Friday, a report ending Thursday still uses 120 minutes. One ending Friday uses 150. Earlier installations keep their existing goals as a starting point.

Daily activity and sleep goals still apply day by day. Editing only weekly goals leaves the daily schedule intact. The optional calorie adjustment takes effect immediately.

## v0.7.167 · Compare workouts

Open **Workouts** and select **Details** under **Workout progress**. Compare this week with the preceding week, then review the last four weeks and your personal bests. Best weeks are seven-day periods ending on the same weekday as the selected date. The calculations exclude later workouts.

Only saved workouts count. For a Garmin activity, sync the watch to Garmin Connect, check Health Connect access, then import the workout. A live activity summary does not add a second workout. When a run lacks distance, its time and session still count. The distance goal stays out of the score unless the known distance already meets it. A week with incomplete distances cannot set a running distance record.

## v0.7.168 · Review 28 days at once

Choose **Progress → Goal calendar → 4 weeks**. Pick a goal and tap a date to see that day's numbers. Use **Open diary** to review the entries. Switch back to **Week** to compare several goals at once.

An arrow shows above or below target. An equals sign means the target was matched. A dash indicates missing or incomplete data. A dot means there was no goal. Only complete readings with a target count in the comparison. Activity and sleep depend on the readings available from Health Connect. Sleep uses the date you woke up.

For a watch check on the Galaxy, sync Garmin Connect and open **Health → Health Connect**. Select **Garmin Connect** as the default source and tap **Sync now**. Compare the steps on a known date with the calendar. If you turned off automatic refresh, tap **Read activity and sleep** on the calendar. Only the most recent 28 days can show connected readings. Older diary entries remain available.

## v0.7.169 · Personalize the Dashboard

Open **Settings → Dashboard** or tap **••• → Arrange shortcuts** on the Dashboard. Move the nutrition summary, connected activity, Health Advisor alerts or fasting timer up or down. The cards appear above meals when applicable. Try **Weekly recap**, **Goal calendar** and **Workouts** as your three shortcuts. Pick icons with labels, icons only or hide the row. Other destinations remain in the **•••** menu. Tap **Save changes** to apply the layout.

To go back to the original cards and shortcuts, use **Reset layout** and **Save changes**. This keeps your other Dashboard preferences.

## v0.7.170 · Read your weekly recap

Open **Progress → Weekly report**. The recap shows days with food logged, changes since the previous week and progress against available protein, water and workout goals. Connected steps and sleep appear when available. The recap is for in-app review. The existing PDF export still lets you choose whether to include connected data.

For a reminder, open **Settings → Notifications**. Allow notifications and turn on **Weekly recap**. The default is Monday at 9 a.m. local time. Select another day and time and tap **Save time** to change it. **Send test** lets you try it immediately. Tap the notification to see the seven complete days ending yesterday. A Monday reminder covers the previous Monday through Sunday.

The reminder is off by default and contains no measurements. Android may delay it. Notification preferences stay on this device. An Android backup includes workout goal history, scheduled changes, saved workouts and the Dashboard layout. Health Connect permissions and live readings stay with Health Connect.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The weekly progress checks cover upgrades from undated settings, scheduled edits and cancellation, Android restore validation, incomplete running distances, historical records, four-week ranges spanning a year boundary, Dashboard defaults, reminder timing and the spring daylight saving gap.
