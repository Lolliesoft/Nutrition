# CalorieContext for Android v0.7.354 · Build 355

## On your Galaxy

Save a copy of your diary with **Settings → Export Android backup** before installing. Install the ARM64 Phone package over your previous development build. Keep the existing installation and data if you see a signature conflict. The x86_64 package is for the emulator. Release-Test contains both architectures.

## Foods and trial access

Open Foods with existing diary entries. **All** should be selected and first in the row. Tap **Recent** to reuse a portion. Open a food and return to keep your selection. Switch to another bottom tab and reopen Foods to start in All again.

This development build opens fully unlocked. In **Settings → CalorieContext Premium → Preview as**, choose a trial or its last day. **Restore Windows backup** is included for all 10 days, including during initial setup. Android backup import and export still require Premium. Try the expired trial to see the Windows restore restriction. Reset the preview when finished. The simulator makes no purchases.

## v0.7.349 · Protected Android backups

In **Settings → Export Android backup**, turn on **Protect with a password**. Enter the same password twice, using 12 to 256 characters, and keep it separately. It cannot be reset. Choose a private folder. Wait for the app to confirm that it saved and verified the file. The app remembers whether you protected the last successful export.

| File | Open it with |
| --- | --- |
| Protected Android backup (.ccbackup) | Import Android backup in v0.7.349 or later, using the original password |
| Standard Android backup (.zip) | Import Android backup |
| Windows backup (.zip) | Restore Windows backup |
| Encrypted diary transfer (.ccdiary) | Encrypted diary transfer on the receiving platform |

Standard ZIPs are unencrypted. Keep health records, photos and attachments private. Android backups contain a full diary snapshot. Use a diary transfer to exchange selected information with Windows.

## v0.7.350 · Reminders and recovery

**Settings → Notifications → Backup reminders** offers Off, every 7 days or every 30 days. Enable Android notifications and the master switch first. The schedule uses local calendar days around 9 a.m. Android may delay delivery. Tapping the reminder opens the export page. You choose the location. The app records the last verified export on this device. Successful exports restart the interval. No files are automatically uploaded.

**Settings → Import Android backup** opens a preview. Check the creation date, diary dates and counts, then go back to leave the diary unchanged. For a protected file, try an incorrect password first, then retry without reselecting the file.

Restoring replaces the current diary. When local data exists, the app must first save and verify a recovery copy. Cancel the picker to cancel the restore. For a protected backup the recovery copy uses the same password. For a standard ZIP the recovery copy is also unencrypted. Keep this copy until you have checked your data. To undo a replacement, open the before-restore copy through Import Android backup.

## v0.7.351 · Android and Windows

Check an edited food with a known serving size in a test diary. Transfer to Windows, edit a meal, transfer back and review the changes. The same food in the same unit should retain compatible Android portion details. A different unit must not inherit incompatible measurements. Importing an unchanged file again should not duplicate diary entries. The separate Android backup format leaves the Windows transfer format unchanged.

## v0.7.352 · Diary storage

Open **Settings → Diary storage** to see the database size, reusable space, attachment size and number of food entries. Run the check before compacting. Space already available for SQLite to reuse is included in the database size. Compact only if there is space to reclaim and a recent backup. The app checks space and data integrity and asks before compacting. Leave the page open until it finishes.

## v0.7.353 · Offline lookups

Try an existing local barcode while offline. When online, try the same barcode and interrupt the connection during an online product review. The local label should remain available. Retry after reconnecting. Check the label before logging the portion.

## v0.7.354 · Longer diaries

The regression fixture covers 3,650 days and 58,400 food entries. It checks Dashboard totals, projected food, streaks, recent foods, meal history, reports, check-ins, attachment data and transfer identities through compaction and backup restore. Your phone’s performance will depend on the amount of data and available storage.
