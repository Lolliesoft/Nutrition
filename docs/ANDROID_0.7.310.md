# CalorieContext v0.7.310 · Android test guide

## Install the update

Back up the diary first from **Settings → Export Android backup** and keep the verified ZIP private. Install **CalorieContext_v0.7.310_Android-ARM64-Phone.apk** over v0.7.300 on a Galaxy. If Android reports a signature conflict, keep the existing installation and the diary. The x86_64 file is for emulators. Release-Test includes both architectures. These are release builds signed with the local test certificate.

Open the gear on Dashboard and choose **Version**. Expect **0.7.310** and **build 311**. Your existing color, diary, widget settings and saved meals should carry over. This update leaves the Windows file formats and diary schema unchanged.

## Walkthrough

| Iteration | What to try |
| --- | --- |
| 301 | Open a day in another year and return to today. Try a narrow screen and larger text. The date shortens as space changes. The calorie band should clear the edges of its card. With system animations disabled the water fill changes immediately. |
| 302 | Reopen the dashboard after midnight. Check a shopping week containing just one recipe from a large library. Unused recipes no longer need to load for the shopping calculation. |
| 303 | Switch between light and dark mode with the Dashboard open. Check that the scanner icon and its background change together. Open Recipes, Pantry, Shopping list and Progress and move between filters. Check the selected color, wrapping and selected-state announcement. |
| 304 | Add Daily, Compact and Quick add. Resize Daily. When space permits, Compact now has a refresh arrow. Make a water entry, use Undo and check totals. Try larger text and two copies with different privacy settings. Passive update requests that arrive together share one refresh. |
| 305 | In Foods → All, type a name quickly, change the search and switch tabs. Only the final results should appear. Try a printed barcode with camera permission denied. For foods with gram shortcuts, try 50, 100 and 150 g, then type a custom amount. Check serving conversions before saving. |
| 306 | Use a recipe category, search, favorite or sort and tap Reset. In Shopping list tick an item, then Undo. Repeat from Have. Undo covers the latest checkmark while the list stays open and unchanged. Stocking pantry items is a separate action. |
| 307 | In Progress compare two weight dates, then restore the full comparison. Try Next and Done in an activity check-in. In Health Connect review the selected day. A slow source search may give a partial list. Retry Sync now when your fitness app has finished syncing. |
| 308 | Export a backup and check the verified size, dates and counts. On a spare test installation preview that backup before restoring. Keep your real diary safe. A failed transfer should never be used as the only backup. |
| 309 | Open **Privacy and permissions** from the welcome screen or Settings. Expand the Health Connect details. Check Android app settings and return. No permission is required to read this page. |
| 310 | Check package identity and integrity with the verification tool below. Repeat on a physical Galaxy, including the One UI launcher, reminders and navigation with a keyboard. |

## Package checks

Start with the clean Android release procedure in [ANDROID_BRANDED_CATALOG.md](https://github.com/Lolliesoft/Nutrition/blob/codex/android-v0.7.0/docs/ANDROID_BRANDED_CATALOG.md#packaging-android-test-apks). Incremental packaging can omit Java metadata. If a notice check fails, rebuild the archive from clean outputs before signing.

Run from the repository root with Java on PATH and set ANDROID_SDK_ROOT to the installed SDK. The comparison APK is your previous test build.

```powershell
python tools/verify_android_release.py publish/CalorieContext-v0.7.310-Android --version 0.7.310 --build 311 --previous publish/CalorieContext-v0.7.300-Android/CalorieContext_v0.7.300_Android-ARM64-Phone.apk --build-tools "$env:ANDROID_SDK_ROOT/build-tools/36.0.0"
```

The tool checks all three APKs, checksums, signing continuity, package identity, version, ABI contents, alignment, embedded notices, offline catalog, OCR payload and changes to requested permissions. Run `dotnet run --project tests/DiaryReports.Tests -c Release` for the diary, transfer and backup regression suite.

## Before public release

Test on real devices with camera access both denied and granted, large text, TalkBack, light and dark modes, the Samsung launcher, screen lock and overnight rollover. Verify live Health Connect readings and revoked permissions, notification delivery, Android file picker behavior and opening an exported diary on Windows. Keep the production signing key separate. Review distribution requirements and privacy declarations before store submission.
