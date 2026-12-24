# CalorieContext for Android v0.7.379–380

**Build 381** combines both iterations. Install the ARM64 test APK over v0.7.378. Leave the app installed to preserve the diary and existing widgets.

## v0.7.379 · Dashboard and water

The Dashboard gives the date and calendar room when text is enlarged. A compact streak still opens the full streak details. The navigation labels, calorie controls and nutrition tabs grow within the available space. The optional water shortcut can take more room, with the other tools available under More.

Tap the drop or total to make a precise correction. The water editor, summary panels and walkthrough hide covered Dashboard actions from screen readers. Closing the editor returns focus to the water shortcut. Android’s extra time for actions extends the usual seven seconds for water Undo. The water log moves actions below their values on narrow displays.

## v0.7.380 · Diary entries and home screen widgets

- A new diary entry made from a recipe with a cooked weight keeps its original conversion between grams and servings. Changes to the recipe library do not change those earlier portions. Existing entries without a conversion keep their original units.
- After restoring a backup, review any pending scans or quick additions again. If the diary date changes during a quick add, check the day before retrying. Deleting the last item in a planned day and later recreating it now records a fresh change for diary transfer.
- Home screen water actions check the selected amount, unit, date, widget settings and refresh number. If the widget has changed, review the refreshed amount and tap again. Undo applies only while the corresponding water log and goal still match.
- Hidden totals stay out of spoken widget summaries. Visible macros include their daily balance when the data is complete. A red bar marks an exceeded target. Read-only widgets open diary history. A widget shortcut waits while an editor or Dashboard panel is open.

## Verification

All 222 regression checks passed. The ARM64, x86_64 and combined test APKs passed signature, permission and widget manifest checks. The build reported duplicate OCR library inputs (XA4301). For each architecture, the packaged library appeared once and matched both inputs byte for byte.

An emulator upgrade from v0.7.378 preserved the pinned widget, its visibility setting and 500 mL logged. Adding 250 mL from the widget and undoing it returned the total to 500 mL. Opening the widget with a 375 mL draft in progress kept the editor open. Dismissing the draft left the log unchanged.

At 320 dp wide, the Dashboard labels fit with Android text at 200%. At 160%, Edit and Remove were reachable for the last drink. Android’s accessibility tree excluded the covered Dashboard controls in the water editor. Spoken feedback and focus behaviour on a physical Galaxy still need a TalkBack check.

## Phone checks

1. Before upgrading, leave a drink in the diary and a widget on the home screen. After upgrading, check the same drink and widget. Try adding water and using Undo from the widget.
2. Increase text size. Check the date, bottom navigation and both nutrition tabs. Open Water log & settings and check the last entry’s Edit and Remove actions.
3. With TalkBack enabled, open the water panel and move through its controls. Check that focus stays inside it. Dismiss it with Back and verify the draft did not change the total.
4. Create a two-serving recipe with a cooked weight of 400 g. Log one serving and edit that entry to 100 g. Confirm the nutrition values halve and that the saved recipe is unchanged.
5. Change a widget’s water amount or hide totals. Check the updated shortcut and its spoken description. With an unsaved water edit open, return home and tap the widget title. The draft should remain open.

## Before enabling purchases

This build uses the existing local trial and a development signing certificate. No payments are enabled. Company registration and Play Console setup remain separate. Before the billing build, confirm the publisher and support contact, application ID, signing plan, price currency, plan names, eligibility for offers and public privacy information. Keep the development signing key and any real diary data out of source control.

Test purchase restoration separately from restoring a diary. Exercise active, canceled but still paid, expired, refunded and offline states with test purchases. Include a device upgrade and an app restart at each access boundary. Verify that read-only history remains available after day 100 and that premium access can be restored without replacing a diary.
