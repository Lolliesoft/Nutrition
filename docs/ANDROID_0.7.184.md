# CalorieContext for Android v0.7.178–184

## Update your Galaxy

Save an Android backup ZIP outside the app using **Settings → Export Android backup**. Open the v0.7.184 **ARM64-Phone** APK and choose **Update**. If Android declines the update, keep your existing installation and diary.

## v0.7.178 · Find targets on the calendar

Open **Progress → Targets**. Use the arrows to change months and tap a date to see calories, protein, carbs, fat and water. The month heading and **Today** both return to today. Week shading marks custom weeks and a dot marks individual day changes. The selected date shows where its targets come from. **Open diary for this date** takes you to that day's entries.

## v0.7.179 · Plan several weeks

Select a future start date and tap **Plan week**. Choose a duration of 1–12 weeks, set nutrition or water, review the dates and save. Each saved block covers seven days. The next block begins immediately after it. Use **Edit week** on any date of a future block to change or remove it. Only matching blocks are replaced. A partially overlapping week stops the whole save.

From today, **Plan week** proposes the next week according to your Progress week preference. **Weekly report → Plan next week** also lets you work from your recap. Existing dates stay fixed when the week preference changes.

## v0.7.180 · Save and reuse templates

In the day or week editor, turn on water or nutrition and enter values. Tap **Save as template** and enter a name like *Training day*. Choose **Templates → Training day → Use template** to fill an editor. Review and save the dates separately. Saving the same name asks before replacing the template. Deleting a template leaves all saved dates intact.

## v0.7.181 · Customize individual days

Select today or a future date and tap **Plan day**. The seven weekday buttons start with that date. Highlight one or more days and choose how many weeks to repeat them. For example, start on a Monday, highlight Monday and Wednesday, then select three weeks to schedule six dates. The preview counts the selected dates and existing plans. You can also edit or remove individual days. Past dates are read-only.

A day takes priority over a custom week. A week takes priority over Profile. Water and nutrition follow this order independently. Switching on nutrition replaces calories and macros together, including any blanks. Switching on water alone keeps the underlying nutrition targets. Saving replaces the selected layer. Removing it reveals the underlying plan. Weekly edits preserve custom days. Activity, sleep and workout goals retain their separate schedules.

## v0.7.182 · Check the weekly budget

Tap **Weekly budget & results** below the calendar or in a weekly report. The calendar opens the selected custom week if present. Otherwise it follows your Progress week preference. A rolling week ends on the selected date. The arrows move seven days at a time.

The budget adds the seven daily calorie targets before activity adjustments and subtracts logged food. Draft meals stay out of the total. Missing calorie targets or incomplete calorie entries leave the balance unavailable. Logged days and average coverage are shown separately. Days without entries do not count toward the daily average.

## v0.7.183 · Review results

Expand calories, protein, carbs, fat or water. Each measure compares only dates with a target and complete logged values. A measured zero counts. Missing data stays missing. Calories count dates at or below target. The other measures count dates at or above target. Tap a daily row to open that diary date.

## v0.7.184 · Backup and restore

Android ZIP backups include custom weeks, custom dates and templates. **Settings → Import Android backup** shows separate counts before you confirm. You can cancel after inspecting the preview. Older backups with no templates or day changes still work. Restore replaces the local diary, so keep a current backup first. These additions are local to Android and do not change Windows transfer formats.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The checks cover leap days, multi-week saves, conflicting dates, template independence, inherited targets, mixed measurement coverage and backup validation. On a test phone, compare a scheduled day across the calendar, Dashboard, weekly results and a restored Android backup.
