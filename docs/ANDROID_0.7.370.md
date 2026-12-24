# CalorieContext for Android v0.7.370

Version code 371 · Phase 5 · Device test build

## Test on a Galaxy

Use `CalorieContext_v0.7.370_Android-ARM64-Phone.apk` for the phone. Install it over the previous signed test build to check the upgrade. If Android reports a signature conflict, keep your existing installation and diary. The x86_64 APK is for an emulator. The combined APK contains both architectures.

Keep a separate copy of your diary before testing recovery. Use a spare device or emulator and synthetic entries for destructive restore tests. This build uses the existing local testing key and trial rules. The release still needs Google Play setup and live billing validation.

## Changes and acceptance checks

| Iteration | How to check it | Expected result |
| --- | --- | --- |
| 0.7.362 | Open a food, immediately change its amount, then save twice quickly. Open a logged item and edit it. | The editor reads the day's data in the background. The preview uses the current amount. A single tap sequence creates one entry. Editing replaces the existing portion. |
| 0.7.363 | Open Dashboard → Nutrients → sliders. Follow a target link, edit it, review the preview, then try removing it. | The preview explains which target will apply after saving. An active Health Advisor limit remains visible when applicable. |
| 0.7.364 | Use a day with one missing sodium value and another food with a known zero. Switch between Consumed and Projected. | Known zero counts as reported. A partial total identifies gaps. Tap the nutrient and correct the logged portion. A planned item cannot change a logged food with the same ID. |
| 0.7.365 | In Foods, tap a portion ▾. Choose **Enter amount once**, preview a decimal amount, reset it, then add it. Rescan a saved product. | Calories follow the amount. The saved default stays intact. A single quick log offers Edit and Undo. A remembered barcode portion shows calories when available. Try **Use 1 label serving** and **Reset portion**. |
| 0.7.366 | Sync the watch app, then run Health Connect sync twice. Revoke one permission, return, inspect several dates and grant it again. | Readings respect current permissions. Repeated refreshes do not double-count readings. Missing, unavailable and measured zero remain distinguishable. |
| 0.7.367 | On a test installation restore a valid Android backup. Compare entry counts and date range. Try a damaged copy. Exchange the same diary twice with Windows. | The restore checks the copied data before committing. Invalid transfers or incomplete restores leave the current diary intact. A second exchange creates no duplicate entries. |
| 0.7.368 | Open Settings → Help Centre → Quick logging & troubleshooting. Stop partway through and resume. | Seven new lessons bring the offline total to 50. Earlier tutorial progress remains available. |
| 0.7.369 | Try light and dark themes, larger system text, a narrow screen and the keyboard. Check TalkBack labels for the portion and Edit controls. | Dashboard totals stay readable. Food details can scroll when the keyboard reduces space. The shaded % column stays aligned. |
| 0.7.370 | Verify the APK and install it over v0.7.361. Check startup, edit a food, and return to the dashboard. | Existing diary entries, preferences and access remain intact. The version screen shows 0.7.370 and build 371. |

## Check the Dashboard layout

On a 360 dp wide emulator, select three nutrients. Open Dashboard → Nutrients and scroll until all three are visible. With Android platform tools on PATH, substitute your emulator serial and run the first command at normal text size. Repeat with 135% text using the second command. The script reads the visible accessibility tree in memory and checks that the three touch targets have labels and do not overlap.

```powershell
python tools/verify_android_dashboard.py --serial emulator-5584 --layout columns
python tools/verify_android_dashboard.py --serial emulator-5584 --layout stacked
```

## Before wider distribution

- Test the phone with a real barcode, the Samsung keyboard and both gesture and three-button navigation.
- Test permission revocation, wearable data and source switching on the Galaxy. Use a test profile for live backup and Windows exchanges.
- Check Premium access on both sides of the trial boundary. Keep barcode scanning free. Verify real purchases, renewals and cancellations once Google Play is configured.
- Review app responsiveness on a physical phone with a large diary and repeat the accessibility checks with TalkBack enabled.
