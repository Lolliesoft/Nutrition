# Android v0.7.372–377 · Premium and diary history

**v0.7.377 · Android build 378** combines all six iterations. Install the ARM64 phone APK over v0.7.371 to retain the diary and original trial date. Uninstalling or clearing storage risks losing the diary.

## What changes and when

The first foreground launch starts the clock. Day 1 lasts 24 hours. The selected diary date has no effect. **Settings → CalorieContext Premium → My access** shows the change dates in local time. A verified Premium period takes precedence through its paid end time, including after cancellation.

| First day | What requires Premium from this point | What stays available without it |
| --- | --- | --- |
| 1 | Android backup import and export, diary export to Windows, encrypted and shared-folder transfers, reusable report settings transfers | Windows backup restore and the ten-day trial |
| 11 | Progress, reports, Health, saved meals, meal planning, recipes, pantry, shopping and starting or scheduling fasts | Basic diary, both scanners, manual check-ins, Windows restore |
| 31 | Food barcode lookup and medication or supplement package lookup | Food name search, manual entry, weight and activity check-ins |
| 51 | Activity check-ins | Weight check-ins, basic logging and Windows restore |
| 101 | Adding, editing and restoring entries, including Windows restore | Read-only diary history and its calendar, Help Centre, notification and privacy controls, Premium details |

The Windows import accepts a Windows backup. It cannot import Android backup archives. Changing plans or restoring data does not grant extra trial days. When a verified paid period ends, access follows time elapsed since first launch.

## Prices and reminders

**Plans** compares illustrative USD prices. Annual is $49.99, saving $57.89 or 54% against twelve $8.99 monthly payments. The $7.99 monthly offer saves 11% against $8.99. Annual saves 48% against twelve offer payments. The offer appears in each countdown, on the day access changes and in read-only mode. Selecting a plan only changes its on-screen explanation.

The Dashboard shows the next change on days 1–10, 21–30, 41–50 and 91–100. Tap it to open **My access**. Under **Settings → Notifications**, access reminders start off. With Android notifications allowed and app notifications enabled, choose the 3-day and 1-day alerts or daily reminders during the ten-day window. Alerts aim for 10 a.m. local time, at most once a day. Android can delay them. Tapping one opens Premium.

**Settings → Help Centre → Trial & Premium** walks through access, scanning, check-ins, reminders and history. The full guide has 56 lessons. A locked lesson remains readable. Practicing a locked action opens its Premium explanation.

## Verification

1. Upgrade without uninstalling. Check the day against the previous installation. Change the diary date and confirm the trial date stays put. Open the new tour and try an Android export. Verify the offer opens before a file picker.
2. Open **Restore Windows backup** before day 101. Cancel the picker. Check that an Android restore, Windows export and encrypted transfer each stop at Premium.
3. Check the Dashboard at the start and end of every countdown. Try opening a locked feature from a tab, Settings, Help, a shortcut and a widget. Return from Premium and confirm the blocked action never runs.
4. Check a food by name and by barcode around day 31. Try typing a valid UPC, resuming a food scan and scanning a supplement. On day 51 verify weight entry still works while adding or changing an activity opens Premium.
5. On day 101, select an earlier diary date. Confirm existing records remain readable and there is no edit, export or restore action. Try widget water and undo shortcuts. Check that no entries change.
6. Run `dotnet run --project tests/DiaryReports.Tests -c Release` for per-day policy, upgrade, cutoff, entitlement, guide, pricing and reminder checks. Test alert timing separately on a physical phone with notifications allowed.

## Build 378 results

The release regression suite passed 219 checks. The ARM64 phone APK is 94,181,426 bytes. Package verification confirmed the signer and 18 requested permissions match v0.7.371. Android reported duplicate OCR library inputs during packaging. Both inputs matched the single packaged copy for each architecture byte for byte.

On an isolated Android 13 emulator, an in-place upgrade from v0.7.371 preserved the trial end time and a 250 mL entry. Android export opened Premium during the trial. Windows restore reached the backup chooser. Advancing the emulator clock produced the three-day reminder on day 8. Tapping it opened My access. Progress on day 11, food barcode on day 31 and Add activity on day 51 opened the appropriate Premium explanations. Record weight still opened on day 51. A new water entry on day 100 was readable on day 101. Help and plan details still opened, and a cold launch returned to Diary history.

These are emulator and model checks. Physical phone delivery timing and live store transactions remain unverified.

## Before public distribution

This test build has no live Google Play checkout, purchase recovery or renewal. It cannot charge or activate a subscription. Store release work includes loading eligible localized offers, confirming purchase and restoration, and verifying renewal, expiration and offline behavior. The local trial remembers the highest observed day across restarts and upgrades. It cannot guarantee continuity after app data is erased or the app is reinstalled. Premium-only backup operations limit data reuse, but do not solve that identity problem.
