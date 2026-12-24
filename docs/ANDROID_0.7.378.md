# Android v0.7.378 · Compact water drop

**Build 379** upgrades v0.7.377 in place. Install the ARM64 phone APK over the existing app to keep your diary. This update uses the existing water entries, daily goals and unit settings.

## On the Dashboard

The calorie arc and nutrition totals share a row when there is room. On smaller displays or at larger text sizes, the rows stack. Water runs across the bottom of the nutrition card. If you put water in the shortcut row or hid it, your choice is preserved. Open **Settings → Dashboard** to enable **Compact water drop** and check that **Log water** is visible.

**Macros** shows the logged amount above each bar and the target and balance beneath it. For example, logging 86 g of protein against a 100 g target leaves 14 g. **Nutrients** shows your selected goals or limits and progress toward them. If only some foods report a nutrient, the card identifies how many have data and avoids claiming a precise remainder. **Projected** includes the selected day’s remaining planned foods. Water always uses the actual logged amount.

- **+** adds one drink. **−** removes up to that amount from the selected date, starting with the most recent drink. It stops at zero.
- Tap the **drop or amount** for an exact change. Select **Add** or **Subtract**, then use the slider, choose a preset or type an amount. Check the date and new total before you confirm. Closing the panel discards the draft.
- **Undo** at the top of the Dashboard reverses the most recent water adjustment for seven seconds. To correct a specific drink later, open **Water log & settings** and use **Edit** or **Remove**.

## Goals and amounts

You can always track water without a goal while the diary is editable. **No goal** means the app shows what you drank without calculating a percentage. On today’s Dashboard, tap **Set goal** to start filling the drop. With 1,200 mL logged toward 2,000 mL, the drop fills to 60%. Beyond the goal the graphic stays full and the percentage continues above 100%. Open the water log on today’s date to edit or clear the goal. Clearing it keeps your drinks.

The panel’s unit picker applies to just that correction. For the usual display unit, open **Water log & settings → Water unit**. Choose mL, litres, US fluid ounces or US cups. The diary stores whole millilitres. The default amount per tap is 250 mL or 8 US fl oz (237 mL). Under **Dashboard + and −**, tap **Change** to match your bottle. Leave the field blank and save to return to the unit default. This shortcut is saved on this phone. Widget amounts are separate.

If a day or week has a custom water goal, the editor shows which override applies. The profile goal applies to days without an override. Edit individual dates or weeks under **Progress → Targets**.

## Checks for a phone upgrade

1. Keep a drink from the previous build. Check its date, amount and time after installing the update.
2. Log water without a goal, set a goal and confirm the existing total is counted. Check a partial fill, a full drop and a total above the goal.
3. Preview a change, switch units and cancel. Confirm the total is unchanged. Save a correction that spans two drinks and undo it. Check the original amounts and times.
4. Try subtracting more than the logged total. Exact subtraction must stay disabled. Quick minus should stop at zero.
5. Switch dates, use a custom amount per tap and reopen the app. Check the selected date, remembered shortcut and a second date’s unaffected entries.
6. Review both nutrition tabs with large text and check that the sheet can scroll above the keyboard. Verify that an edit from a stale panel does not overwrite another change.
7. Run `dotnet run --project tests/DiaryReports.Tests -c Release` for the water, transfer, access and diary regression checks.

## Build 379 verification

- The Release regression suite passed, including exact additions, multi-entry corrections, stale edits and Undo.
- The Android emulator retained a 250 mL entry across the upgrade from v0.7.377. Adding 950 mL against a 2,000 mL goal showed 60%. Subtracting 125 mL and using Undo restored 1,200 mL.
- The signed emulator build kept a 1,500 mL draft when switching to Subtract and disabled saving it against 1,200 mL. Dragging the slider to 531 mL previewed 669 mL. Cancel kept the original 1,200 mL.
- With sample targets, 10.9 g of protein left 89.1 g toward 100 g. Sodium showed 1,530 mg left under a 2,000 mg limit. Cholesterol showed 12 mg over a 200 mg test limit in red.
- The ARM64, x86_64 and combined APKs passed release verification. Their signing certificate and 18 requested permissions match v0.7.377. The build reported duplicate OCR library inputs. Each packaged architecture contains one copy matching both inputs byte for byte.

The physical phone upgrade and accessibility checks remain for device testing.
