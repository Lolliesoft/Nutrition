# CalorieContext v0.7.207 · Android and Windows

## Try the new builds

Keep a full backup of each diary. Install the ARM64 test APK over your previous Android build. For Windows, close the old app, extract the entire x64 ZIP into a new folder and open CalorieContext.exe. The Windows app requires the .NET 10 Desktop Runtime for x64 and continues to use the existing diary.

## Send a schedule and templates together · v0.7.201

1. Open **Settings → Encrypted diary transfer** on Android or **File → Encrypted diary transfer** on Windows.
2. Choose **Target schedule and templates**, select dates, enter a passphrase twice and choose **Review target export**. The range applies to scheduled dates. The file includes all saved target templates. You can still choose either type separately.
3. Check both ends of the suggested range. If the selection cuts a custom week, the preview includes the full week and any additional custom days. Cancel if you prefer a narrower selection. Only the reviewed snapshot is exported.
4. Save the encrypted `.ccdiary` file or send it via the existing shared folder. Import it on the other device and review new items and conflicts. Importing the same file again should leave matching items unchanged.

The transfer uses the v0.7.200 calendar format. It does not send the profile or remove items missing from the file. A transfer is separate from a full backup.

## Plan a week

- **v0.7.202** · In the Windows diary, the daily summary shows the source of the nutrition and water goals separately. Click the weekly balance or **Weekly budget** to open its seven days. That budget uses food calories before activity adjustments. The projection includes remaining meal drafts.
- **v0.7.203** · In **Tools → Target calendar → Copy / move**, choose the first date, duration of 1–12 weeks and an empty future destination. Include entire custom weeks. Copy keeps the source. Move clears it and is available only for future dates. Review the before and after values. **Undo change** restores the most recent eligible calendar edit, even after closing and reopening the app. Accepting imported dates clears that undo. A day is editable from today and a week must start in the future.
- **v0.7.204** · On Android, open **Progress → Targets → Plan day**. On Windows, choose **Plan targets → One day**. Choose weekdays, weekends, every day or individual days. The first seven-day cycle starts on the selected date. Apply for up to 12 weeks and check the range before saving. Use week mode to repeat entire weeks and preserve custom days. Repeats create individual calendar entries immediately and end after the chosen duration. Changing a saved template leaves existing dates alone.

## Monthly nutrition · v0.7.205–206

Open **Progress → Targets → Monthly nutrition** on Android or **Tools → Target calendar → Monthly** on Windows. Use the month arrows to change periods. The current month runs through today, compared with the same number of dates in the prior month when available. Other months use full calendar months.

- **Averages** compares complete logged days for each measure. The day counts can differ between nutrients.
- **Meal plans** compares each day's logged food with its saved plan or, if none exists, the current draft. Averages include only dates with complete totals on both sides for that measure. Higher, lower or matching amounts must appear on at least two thirds of three or more comparable days to show a consistent pattern. Portions are compared at one decimal place.
- **Targets** compares daily goals and actual amounts on the same dates. Remaining drafts do not increase the logged amount.
- **Daily detail** shows energy in kcal and water in mL. A dash indicates an unavailable value. An explicit zero for food is counted.

Windows starts keeping the first planned totals when a meal plan is logged in this build. Previously consumed drafts cannot be reconstructed. Android uses its existing saved comparisons. Live drafts can change. These comparison records remain in the local diary and its full backups. The calendar transfer carries schedules and templates only.

**Save all sections as PDF** on Android or **Save monthly PDF** on Windows exports all four sections for the displayed period. The weekly Windows report remains available from **Weekly budget**.

## Regression checks · v0.7.207

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The Android branch includes cross-platform tests for the combined preview, conflict handling, repeat selection, copying, moving, undo, historical target sources and complete-day comparisons. Run `dotnet run --project tests/TargetPlanner.Smoke -c Release` on Windows for a disposable diary, light and dark planner views, weekly and monthly PDFs and a backup round trip. Pass an output directory after `--` to keep the synthetic samples.
