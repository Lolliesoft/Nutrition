# CalorieContext for Android v0.7.342 · Build 343

## Updating your Galaxy

Use **Settings → Export Android backup** to keep a private copy of your diary before testing. Install the ARM64 Phone APK over the existing development build. The x86_64 APK is for the emulator. Release-Test includes both architectures. Choose one package. If Android reports a signature conflict, leave the installed app and its data in place.

## v0.7.337 · Opening the diary

1. Close the app from Recent apps and launch it from its home-screen icon. Check the splash, the selected theme and the first populated Dashboard. On Android 12 and later the system splash takes the place of the additional timed logo.
2. Check the saved diary, targets and shortcuts. With a reminder scheduled, return from the home screen and check the reminder again. The app schedules reminder refreshes after the first frame.
3. On a separate, fresh installation check that first-run setup and Help Centre still open. Keep the diary on the upgrade device intact.

## v0.7.338 · Barcode lookup and food search

Open the barcode scanner from Dashboard. The scan actions and number field remain available. The automatic lookup card has been removed. Scan a saved barcode, try an unmatched number and repeat in **Scan several**. A local match should open without an online lookup. On a confirmed miss, automatic lookup can use Open Food Facts and USDA if a key is configured.

**Settings → Privacy and permissions → Look up unmatched barcodes online** is on by default. An explicit offline choice survives an update. Turn it off, retry an unmatched code and check that the app does not automatically send it. Turn it back on to test online fallback. A failed local read should offer recovery instead of being treated as a missing label.

For a repeatable offline check, type `027000612323` and tap **Look up**. The keyboard should close so you can see **Choose portion**. Check the USDA Branded versions of Wesson vegetable oil. Enter an incomplete code to confirm that it stays editable.

In **Foods**, switch between recent foods and the larger library. Change a portion, save it and open the food again. Check that the new portion appears when repeating the entry.

## v0.7.339 · Switching dates

Choose two dates with different meals and switch between them quickly. Only the last selected date should populate the Dashboard. Check the date, water, meal totals and planned foods together. Switch between Macros and Nutrients and open and close a meal. A failed load should let you retry without showing the previous day's foods as today's.

## v0.7.340 · Entering data on a small screen

Increase the Android font size. Enter a food manually and use the keyboard's **Next** action. Repeat with a label, expanding additional nutrition fields. Check that hidden fields are skipped and the last visible input and save actions remain reachable. Try an invalid portion and correct it without losing the other values.

## v0.7.341 · Theme and Recent apps

1. Start from Ocean Blue. Tap the Dashboard brush, choose Royal Purple and return to Dashboard.
2. Press **|||** on a Galaxy or swipe up and hold for Recent apps. Check the icon above the app card as well as the Dashboard header. There should be one CalorieContext card. Check the home-screen icon too.
3. Reopen the card. Switch back to Ocean Blue and repeat. Close the app, reopen from its launcher icon and check the theme again. If you use a widget, open it and check the destination. Try light and dark appearance with larger text.

The launcher and themed diary activities use matching logo resources. The app also sets the Android task description. Check the actual Recent apps display on Samsung One UI separately from the emulator.

## v0.7.342 · Corrections and recovery

Add water twice from the water log and undo the latest addition. The first entry should remain. Try removing a saved water entry and cancel the confirmation. Edit a diary note, press Back and choose to keep editing. Save and reopen it. Clear a saved note and check the confirmation.

On a sample diary, try duplicating, moving and deleting a food. Undo each change when offered. Check the date and meal totals after each action. If the underlying entry changes, undo should leave the newer edit in place.
