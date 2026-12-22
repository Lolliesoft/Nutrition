# CalorieContext v0.7.318 · Android build 319

## Update a Galaxy

1. In your existing installation open **Settings → Export Android backup**. Wait for verification and keep the ZIP private.
2. Install **CalorieContext_v0.7.318_Android-ARM64-Phone.apk** over the existing test build. If Android reports a signature mismatch, keep the existing installation and your diary.
3. Check **Settings → Version** for **0.7.318** and **build 319**. Review a few recent days, a planned meal and your settings.

The x86_64 package is for emulators. Release-Test combines both architectures. All three use the local test certificate. The update preserves the diary schema, Android backup format and Windows exchange formats.

## Phone walkthrough

| Iteration | What to try |
| --- | --- |
| 311 | Open the app with the Dashboard selected. Check a saved Kitchen or Fitness layout. Only the selected shortcuts are constructed. Watch panels wait for the saved day layout. Leave and return during a refresh. |
| 312 | Increase system text size, then try split screen. The pencil can replace the Edit label in the header. Check that Dashboard and Progress remain legible and + stays centered. The three shortcuts above the tabs can show both icon and label, text alone or icons alone. Explicit icons-only and More-only settings still apply. The water heading makes room for the – and + controls on narrow displays. |
| 313 | In **Foods → Recent**, search for an exact name alongside a longer match. On a food with a portion picker, tap its amount and choose **Half once** or **Double once**. Check the amount and calories before tapping +. Check Undo and any duplicate or Advisor prompts. A saved default stays in place. A logged portion can still become the most recent portion. |
| 314 | Scan a printed barcode. Try two packages in view, continuous scan with a repeat code, camera denial, Settings, backgrounding and returning. If the decoder detects multiple distinct products in one frame, isolate one. Use the printed number in dim light. Check the product name and serving before logging. |
| 315 | With a synced watch, compare Garmin Connect, Samsung Health and All sources for the same date. An alternate app hint indicates recent contributions. It does not guarantee data that day. Missing, unavailable and denied readings stay separate. Leave during sync, then retry. |
| 316 | Add Daily, Compact and Quick add widgets. Hide totals and remove water actions, then restore each independently. Check resize, day rollover, water and Undo. Try the One UI launcher after the phone has slept. No additional polling or alarms are required. |
| 317 | In **Progress → Overview**, tap the date range. Try **Choose a date** and **Go to current week** with rolling, Sunday and Monday weeks. Return to Dashboard and confirm its date is unchanged. Review a weekly PDF with several selected sections and check continued tables, date ranges and page numbers. |
| 318 | Preview Android and Windows ZIPs. Test a restore only on a spare installation. Confirm counts and recovery verification before replacing any diary. Try an incomplete file and a streamed document. If storage runs short, free space and select the backup again. |

## Repeatable checks

Start with the [clean Android packaging procedure](https://github.com/Lolliesoft/Nutrition/blob/codex/android-v0.7.0/docs/ANDROID_BRANDED_CATALOG.md#packaging-android-test-apks) for every release candidate, including small layout changes. An incremental publish can drop Java resources and notices. If the archive is missing them, run the clean build again before signing.

Run `dotnet run --project tests/DiaryReports.Tests -c Release` from the Android checkout. The suite exercises offline catalog search, the diary, backup validation, provider timeouts and device-independent widget rules. Run `dotnet run --project tests/TargetPlanner.Smoke -c Release` from the Windows checkout. Use the existing APK verifier with the previous signed ARM64 build for comparison.

```powershell
python tools/verify_android_release.py publish/CalorieContext-v0.7.318-Android --version 0.7.318 --build 319 --previous publish/CalorieContext-v0.7.310-Android/CalorieContext_v0.7.310_Android-ARM64-Phone.apk --build-tools "C:/Program Files (x86)/Android/android-sdk/build-tools/36.0.0"
```

Use a physical phone to judge end-to-end launch performance, focus and barcode detection in different lighting, actual watch data, widget behavior under battery restrictions and notification delivery.
