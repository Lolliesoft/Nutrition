# CalorieContext for Android v0.7.330 · Build 331

## Install the development update

1. Save a verified ZIP using **Settings → Export Android backup** on the previous version. Keep it private.
2. Install **CalorieContext_v0.7.330_Android-ARM64-Phone.apk** over the existing test build on a Galaxy. Use **x86_64-Emulator** on an x86_64 emulator. **Release-Test** includes both architectures. Only one APK is needed. If Android reports a certificate conflict, keep the installed app and diary intact.
3. Check **Settings → About** for version 0.7.330 and build 331. Under **Settings → CalorieContext Premium**, the initial status is **All features unlocked**. No trial starts until you choose one. All payment screens are simulations.

## 325 · Activity calories

Open **Dashboard → Check-in → Add activity**. Estimate uses a weight on or before the selected day. A change to this field applies only to this activity. Try walking at 3 mph for 30 minutes with a weight of 80 kg. The display should show about **118 active kcal**. Switch to lb, change the duration and check that the estimate updates. Save, edit, restart and check the day's activity total.

Use **Manual** for an activity outside the list, a device readout, or a time-only entry. Choose active calories, total calories, unsure of type or duration only. Only active values contribute to the active subtotal. A missing reading and a reported zero have different meanings. Individual entries do not change food targets. Existing optional daily Health Connect adjustments are separate.

## 326 · Intensity and watch sessions

The 27 choices cover walking, running, cycling, ice hockey, yoga, Pilates and strength training. The estimate uses the shared Windows calculation with an allowance for energy at rest. The [2024 Adult Compendium](https://pacompendium.com/adult-compendium/) supplies activity codes and intensity values. Results are population estimates. Use **How we estimate calories** to check the basis.

For a watch test, save or link a workout from Health Connect, then select the same date and open **Check-in → Add activity → Watch**. Selecting a saved session should return to that entry with no new activity. Compare a similar manual entry and check the duplicate prompt before saving. Watch energy takes precedence over an estimate when the session has a reading. Verify that Android backup and restore retain the activity's energy type and weight basis.

## 327–328 · Access and plans

Use **Settings → CalorieContext Premium → Preview as**. The selection survives app restart on this device. The simulator has its own local preferences, independent of diary files, backup and device-to-device transfers. To return to full access, select **Unlocked · All features**. **Reset test purchases** also clears the sample purchase.

| Selection | Expected access |
| --- | --- |
| Unlocked | Every feature, with no subscription or countdown |
| Start 10-day trial | All features except Export Android backup, Import Android backup and Restore Windows backup |
| Trial · Last day | The same trial access for one remaining day |
| Free · Trial ended | Basic logging and activity check-ins remain. The three backup actions, barcode scanner, Health tools, saved meals and planning, recipes, pantry, shopping list and fasting setup require Premium |
| Premium · Monthly or Annual | All features including the three backup actions |
| Renewal canceled | Full access until the end of the simulated paid period |
| Free · Plan expired | The same restrictions as the end of the trial |

Each new trial selection starts a fresh test clock. Trial length is 240 elapsed hours. Changing the selected diary date or time zone does not advance the clock. Times are shown in local time. Trial expiry never initiates payment.

## 329 · Upgrade and restore checks

1. Start the trial. Tap **Export Android backup**. Check that the upgrade page names the selected feature before any file picker opens. Back out and confirm that barcode lookup still opens.
2. Try **Free · Trial ended**. Open a restricted feature from the Dashboard, Foods, Quick add, a widget or the Help Centre. Basic breakfast, lunch, dinner and snack logging should still work. Saved data remains in the diary. A running fast can finish or be stopped. A health reminder can still show its existing schedule.
3. Try the example **$8.99 monthly** and **$49.99 annual** plans. Select **Preview checkout** and confirm a simulated purchase during the trial. Retry a previously locked action. A purchase never automatically replays that action.
4. Select the free scenario after a simulated purchase, then choose **Plans → Restore purchase**. The current simulated purchase should return without a second charge. Check **Manage renewal** and cancel. Verify the access-through time, then choose **Preview after expiry** and check that the expired purchase no longer restores. Repeat for the other period.
5. Choose **Reset test purchases**. Confirm that all features are available, the sample purchase has gone and the diary is unchanged. Leave the device unlocked for ordinary development testing.

## 330 · Verification and distribution

Run `dotnet run --project tests/DiaryReports.Tests -c Release`. Follow the [clean Android package procedure](ANDROID_BRANDED_CATALOG.md#packaging-android-test-apks), sign with the previous project test key and check the three packages with the existing verifier.

```powershell
python tools/verify_android_release.py publish/CalorieContext-v0.7.330-Android --version 0.7.330 --build 331 --previous publish/CalorieContext-v0.7.324-Android/CalorieContext_v0.7.324_Android-ARM64-Phone.apk --build-tools "C:/Program Files (x86)/Android/android-sdk/build-tools/36.0.0"
```

**Development distribution only.** No Google Play billing client or account is connected. Test prices are examples with currency still to be selected. The device clock and sample receipts are for local testing. Before public distribution, remove the simulator and its unlock path, replace the local provider with verified purchase state, choose trial enrollment on first launch, and configure products and localized prices in Play Console. Verify purchase acknowledgement, renewal, cancellation, grace periods, holds, refunds, reinstallation, offline behavior and restoration through [Play Billing tests](https://developer.android.com/google/play/billing/test). Review the final terms and privacy disclosures before release.
