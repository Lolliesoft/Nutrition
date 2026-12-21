# CalorieContext v0.7.300 · Test guide

## Install and verify

Back up the diary before installing. On a Galaxy use **CalorieContext_v0.7.300_Android-ARM64-Phone.apk** over your previous test build. The x86_64 file is for emulators. Release-Test includes both architectures. If Android reports a signature conflict, keep your existing installation and diary.

Tap the gear on the Dashboard and select **Version**. Expect **0.7.300** and **build 301**. Copy version details includes only the app name, platform, version and build. These builds use the existing test certificate. Keep them separate from a store release.

## Home screen

- **v0.7.291** · Hold an empty area on the Android home screen. Choose Widgets → CalorieContext. Place Daily overview, then go to Settings → Home screen widgets. Select calories remaining or consumed, the macro rows and whether to show water. Tap Save widget in that card. Totals start hidden. Use the eye to hide them again. Existing Daily widgets keep the earlier visibility choice on upgrade. Each copy is independent. The widget uses today’s logged foods, even if you’re browsing another day or viewing Projected in the app.
- **v0.7.292** · Place Quick add. In widget settings choose buttons, use ↑ to reorder them, and enter an amount per water tap. Leave it blank for the default in the current water units. A custom amount stays the same volume after a unit change. Try adding water once, then Undo. Undo is temporary and requires that the log has not changed. Check the water log inside the app if it’s no longer available.
- **v0.7.293** · Try Compact on a 2 × 2 grid. Show its totals while leaving Daily hidden. Test light and dark mode. When Daily is resized to a narrow width, it switches to the compact presentation. Widen it again for the chosen macros. Quick add uses icons alone at very narrow widths. Actual dimensions depend on your launcher, text size and grid. Widget settings stay on this phone and are excluded from diary backups.

## Recipes and dashboard

- **v0.7.294** · In Recipes, use Sort for recently logged recipes, alphabetical order, calories per serving or serving count. Recent uses diary entries through today. Plans alone do not count. Use Copy on a recipe, give it a distinct name and edit the new recipe. Check that the original, including its photo, stays intact.
- **v0.7.295–296** · Dashboard → Edit → Summary cards lets you turn on Next planned meal or Kitchen summary individually. Applying the Kitchen layout enables both. Save changes. Next planned shows the first remaining draft meal in diary order for the selected date. Review opens the planned food editor. The card disappears when there are no drafts left. Kitchen shows today’s pantry counts and the shopping week containing the selected date. The date count includes in-stock batches past their date or due in the next seven days. Open Pantry or Shopping to act on them.
- **v0.7.297** · In Shopping list → Purchased, choose Stock pantry. The selection starts with visible purchases that have usable amounts and haven’t already been stocked. Clear any unwanted items and pick a location for each batch. Confirm to add them together. Purchases stay checked. Add best-before dates later in Pantry. A stale or repeated selection is rejected as a unit.

## Take a grocery list to Windows and back

1. **Android** · Open the right shopping week. Use Windows → Export from Prices & packs → Share for Windows → Save file. Transfer the .ccshop.json file to your PC. It contains dates, item names, quantities, units and optional prices for items still to buy. Use the same currency on both devices.
2. **Windows v0.7.300** · In Weekly groceries choose Open Android list. Edit amounts, pack sizes, prices and purchase status. Use Keep item changes for each row, then Save changes for Android. Transfer the new .ccchanges.json file to your phone. This edits a copy. The original list and Windows meal plan and price defaults stay intact.
3. **Android** · Return to the same shopping week. Select Windows → Review Windows changes and choose the reply. Check the rows you want. A change on the phone since export is flagged for review. Leave it unchecked to keep the local values. Completed, missing, combined and unresolved items are skipped. Check prices carefully since they also apply to future lists with the same item name and unit.
4. Apply the selection and confirm. The app rechecks the list and prices before saving in one transaction. Only selected edits are applied. Use Stock pantry separately for purchases. No automatic sync or server is involved.

## Milestone checks

Check the heavier calorie arc at its crown and rounded ends on the dashboard in normal and compact modes. Verify the over-target and approaching-target colours. Export an Android backup and test restore on a separate test installation. Confirm recipes, planned meals, shopping quantities, prices, stock locations and dashboard choices. Keep the original installation intact.

Run `dotnet run --project tests/DiaryReports.Tests -c Release` on the Android branch. Run `dotnet run --project tests/TargetPlanner.Smoke -c Release` on the Windows branch for the WPF editor and report tests.
