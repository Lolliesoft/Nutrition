# CalorieContext v0.7.200 • Targets on Android and Windows

## Before you start

Back up both diaries. Keep the backups until you have checked the results on both devices. Install the ARM64 phone APK as an update over the previous test build. On Windows, close the older desktop app, extract the full x64 ZIP to a new folder and run CalorieContext.exe. It uses your existing Windows diary. This build needs the .NET 10 Desktop Runtime for x64.

## Try one week

1. In Windows, open **Tools → Target calendar**. On Android, open **Progress → Targets**.
2. Pick a future date. Choose **Seven days** on Windows, enter calorie, macro and water goals and select **Review targets**. Confirm the week. Any weekday can be the start.
3. Select one date in that week. Choose **One day** and enter just a water goal. Review the change. The day keeps the week's nutrition targets. A dot marks the custom day.
4. Give your settings a name and select **Save as template**. Choose **Use** on another date to load them. Review before saving. Editing or deleting a template leaves the dates that already used it alone.
5. In **Weekly budget**, compare actual food with the projection that includes the remaining meal drafts. Select a date to see which goals apply. **Open diary date** takes you to the food log.
6. In **Trends**, choose calories, protein, carbs, fat or water and 4, 8 or 12 weeks. Select a bar to inspect its seven days. **Save PDF** exports the selected week's budget, daily targets and the selected trend.

## Exchange schedules and templates

Use **Settings → Encrypted diary transfer** on Android or **File → Encrypted diary transfer** on Windows. Use v0.7.200 or newer on both devices for these options.

- Choose **Target schedule** to send custom dates and weeks. Include all seven dates of each week in your range. If a date range cuts through a custom week, expand the range and try again.
- Choose **Target templates** in a separate export to send your saved templates.
- Save the encrypted .ccdiary file, move it to the other device or use the shared diary folder, and import it there using the same passphrase. Keep the passphrase separate from the file.
- Review the incoming values. New items start selected. Where two versions differ, the receiving device keeps its own values unless you choose the incoming ones. A week with a different start cannot overwrite an overlapping week. Adjust the conflicting week first if you intend to replace it.
- Confirm the import. On Android, accepting changes to dates also clears the previous schedule undo. Check the dates in the calendar, then import the same file again. An unchanged schedule should give you no more changes to apply.

Transfers run when you export and import. They do not delete schedules absent from the file or change the receiving device's profile. You can send daily nutrition defaults separately. Older diary formats remain readable. A transfer carries the selected information only. Use a full backup for recovery.

## How to read the figures

A custom day takes priority over a custom week, then the profile supplies defaults. Water and nutrition are independent. Leaving all four nutrition fields blank inherits the underlying nutrition values. If any nutrition field is filled, other blank nutrition fields are unset. The editor lets you change today and future dates, and weeks starting in the future.

Windows normally groups Monday through Sunday. Selecting a custom week uses its start instead. The weekly balance subtracts logged food from the calorie budget before activity adjustments. A projection also subtracts unlogged drafts. A dash indicates a missing or incomplete value. The chart counts days with both a target and a complete value for the selected measure. Calories count at or below the target. The other measures count at or above it.

## Changes by iteration

| Iteration | What to check |
| --- | --- |
| v0.7.192 | Windows diary and meal planner use dated nutrition and water targets. |
| v0.7.193 | The Windows calendar lets you pick a day, set a custom week and review changes. |
| v0.7.194 | Weekly budgets show logged food and projected meals separately. |
| v0.7.195 | Encrypted schedule transfers work in either direction with a choice for each difference. |
| v0.7.196 | Save, reuse, delete and transfer templates. |
| v0.7.197 | Compare 4, 8 or 12 weeks and export a weekly PDF with the chart. |
| v0.7.198 | Backups preserve calendar entries. Restore validation checks these entries. |
| v0.7.199 | Calendar queries load the selected month and up to 12 weeks of results. Tables and controls adapt to window size. |
| v0.7.200 | The combined Android and Windows builds include the reviewed transfer workflow. |

## Development checks

Run the desktop tests with `dotnet run --project tests/DiaryReports.Tests -c Release`. On the Android branch this also exercises the phone data layer and both directions of encrypted exchange. On Windows, `dotnet run --project tests/TargetPlanner.Smoke -c Release` uses a disposable diary and renders the calendar, weekly summary, charts and PDF. Pass a directory after `--` to retain the synthetic samples.
