# CalorieContext for Android v0.7.185–191

## Update your Galaxy

Use **Settings → Export Android backup** and keep the ZIP outside the app. Open the v0.7.191 ARM64 phone APK and choose **Update**. If Android refuses the update, leave the existing installation in place to protect the diary.

## v0.7.185 · Open the budget from the Dashboard

Under **Settings → Dashboard → Summary cards**, turn on **Weekly calorie budget** and tap **Save changes**. This shortcut starts off so the update preserves your layout. Tap the weekly balance to open the budget. A date in a custom week uses that week. Other dates follow your week preference in Progress. A rolling week ends on the selected date.

Tap **Custom day targets** or the week target button to open **Progress → Targets** on that date. This works even with the budget shortcut off.

## v0.7.186 · Include meals you’ve planned

Open **Progress → Targets → Weekly budget & results**. Logged food counts toward the main balance. The separate **Projected** card appears when the week has unlogged meal drafts. It shows how much of the weekly budget would remain if you logged them all. For example, with 1,160 kcal left and a 530 kcal dinner planned, the projected balance is 630 kcal. Log the dinner to move it into the actual total. The projection disappears when no drafts remain.

A missing daily target or incomplete calorie values can prevent a calculation. An incomplete draft only affects the projection. The budget uses scheduled calories before activity adjustments.

## v0.7.187 · Review dates before saving

Choose a date in **Progress → Targets** and plan a day or week. Tap **Review day targets** or **Review week targets**. Each affected date shows its current and proposed nutrition and water targets. A custom day may keep some or all of its values when the surrounding week changes. The same preview appears before removals. Tap **Cancel** or Back to keep editing. Only the confirmation button applies the changes.

## v0.7.188 · Undo the last change

Scroll below the selected date in **Progress → Targets**. Choose **Undo last schedule change** and review the dates before confirming. A save, removal, copy or move replaces the previous undo. Undo restores both ends of a move in one step and clears the undo. You can undo while every affected day is today or later and every affected week starts in the future. Closing the app preserves the undo. Android backups include it and the Dashboard preference.

## v0.7.189 · Copy or move a schedule

Select a date and tap **Copy or move schedule**. Inside a custom week the original start defaults to the beginning of that week. Choose 1–12 whole weeks and a future destination. Dates keep their relative positions, so choose the same start weekday to keep the same weekday pattern.

Copy can reuse past plans. Move requires a future source. Both operations require complete custom weeks and an empty, non-overlapping destination. A weekly plan and its day overrides travel together. Gaps still follow the Profile. Food entries, water logs and templates stay where they are.

## v0.7.190 · Compare 4, 8 or 12 weeks

Tap **Target trends** below the calendar or on the weekly budget page. Select calories, protein, carbs, fat or water and a time span. Bars show the share of days meeting that measure’s target each week. Calories count days at or below the target. The other measures count days at or above it. The headline uses all comparable days across the range. Missing measurements and days without targets stay out of the calculation. A recorded zero counts. Tap a bar for that week’s results, then expand a measure to open a diary date.

## v0.7.191 · Save a report with your targets

Open **Progress → Weekly report** or its **Monthly review**. Tap **Save PDF…** and turn on **Daily targets & calorie budget**. This optional section includes logged calorie totals, coverage, budget differences and each date’s calorie and macro targets. Select **Water** as well to include water targets. Monthly breakdowns include the dates within the selected month and mark how many days have entries. Drafts stay out of the report. Check your section selections before sharing.

## Developer checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. The target review tests cover stale previews, conflicting destinations, moving across calendar boundaries, clearing and restoring schedules, projections after logging, backup round trips, chart coverage and PDF sections. The Windows transfer format is unchanged.
