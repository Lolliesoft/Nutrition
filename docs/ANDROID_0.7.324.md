# CalorieContext for Android v0.7.324 · Build 325

## Update and explore

1. On your phone, use **Settings → Export Android backup**. Store the verified ZIP privately.
2. Install **CalorieContext_v0.7.324_Android-ARM64-Phone.apk** over the current test app. Keep the current installation if Android reports a signature mismatch. Use the x86_64 package for an emulator. Release-Test includes both architectures.
3. Check **Settings → About** for 0.7.324 and build 325. On an upgrade, use **Settings → Help Centre → Start guided tour**. The tour doesn't automatically open for existing diaries.

## Changes to try

### 319 · Diary streaks

On today’s dashboard, tap the streak or use Settings → Diary streak. A day counts when it has logged food, including manual entries. Milestones are 3, 7, 14, 30 and 100 consecutive days. Badges can be earned without enabling animations. Check the banner with the first food on a milestone day, then add another food and verify the celebration doesn't repeat. Check reduced motion, hide the streak and re-enable it. Check historical streaks after an Android backup restore. History unlocks quietly.

### 320 · Online barcode lookup

Use the printed number on the barcode page. Try a known local code and an unmatched valid code. The first local miss offers a one-time choice. Turn on sends that code and future unmatched codes to Open Food Facts and, if a USDA key is configured, USDA. Stay offline keeps local search and allows a one-time Search online. Change the switch, relaunch and check it persists. Camera access, barcode lookup and diary backups are independent.

### 321 · Canadian labels and connected readings

Find an apple with the **Health Canada · CNF 2026** source. Change the serving and compare the combined saturated and trans fat percentage, sugars, potassium and bilingual footer with a USDA entry. A missing component must leave its combined percentage blank. Reopen the saved entry. Check the Fitbit wording under Missing a reading in Health Connect.

### 322 · About

Open the disclaimer, privacy, terms, software licenses and data sources. The built-in notices are available offline. External links require a connection. Tap the studio logo to enlarge it. Check that the copyright uses the build year and that Version details still works.

### 323 · Guided tour

On a spare fresh install, set up the profile or skip setup. Try Start tour, Back, Next, Show steps, Finish later and Skip tour. Use a highlighted control or its action, then Android Back to resume. These are live app screens. Changes you save and quick adds affect this diary. No sample meals or health entries are inserted. Check a compact layout and a large system font. If a control is off screen, the action in the lesson remains available.

Part one covers the diary date, calorie gauge, meals, barcode, portions, water, nutrients, plans, Quick add and streaks. Part two covers favorites, recipes, kitchen, Health Advisor, check-ins, connected devices, Progress, fasting, themes and backups. Continue immediately or resume later. The automatic invitation ends after two distinct local days of use. Skipping turns off future invitations. A backup restore from Welcome and an upgrade bypass enrollment. Tour progress is local to this installation.

### 324 · Help Centre

Search for “Fitbit”, “water” or “Windows ZIP”. Open a result and try **Show me on the dashboard**. This shows a single interactive lesson without changing your saved place. Check resume after restarting, jump to part two, replay the full guide from About and verify that a finished guide remains available. Search and articles work offline. Features opened from the guide retain their normal network and permission requirements.

## Verification and publication

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. Follow the [clean Android packaging procedure](ANDROID_BRANDED_CATALOG.md#packaging-android-test-apks) and verify the signed packages against the preceding ARM64 build.

```powershell
python tools/verify_android_release.py publish/CalorieContext-v0.7.324-Android --version 0.7.324 --build 325 --previous publish/CalorieContext-v0.7.318-Android/CalorieContext_v0.7.318_Android-ARM64-Phone.apk --build-tools "C:/Program Files (x86)/Android/android-sdk/build-tools/36.0.0"
```

These packages use a local test certificate. Before store submission, review the policy text, terms, medical claims and notices for each intended market, verify a direct privacy contact, publish a public privacy policy and complete the Play Console health and data declarations. See [Google Play’s health policy](https://support.google.com/googleplay/android-developer/answer/16679511?hl=en) and [user data policy](https://support.google.com/googleplay/android-developer/answer/10144311?hl=en).
