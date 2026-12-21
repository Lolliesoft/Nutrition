# CalorieContext Android v0.7.290

## Update your phone

Make an Android backup first. Install **CalorieContext_v0.7.290_Android-ARM64-Phone.apk** over the earlier test build on a Galaxy. If Android reports a signature conflict, keep the installed app and its data. The x86_64 build is for emulators. Release-Test includes both architectures.

The update keeps your existing dashboard and theme. Start with **Dashboard → Recipes**. If you previously hid the shortcut, use **••• → Recipes**.

## Recipes and groceries

- **v0.7.282** brings My recipes, New recipe and Import recipe together. Try creating a recipe, returning to your saved list and opening it again. Existing drafts, search and favourites are still available. If there is little vertical space, tap **Kitchen** on the Recipes toolbar for the kitchen tools.
- **v0.7.283** puts Pantry in Recipes. Check the stock summary, then tap Pantry for the full inventory. Use From pantry to explore meals using ingredients on hand.
- **v0.7.284** shows how much shopping remains for the week containing the selected dashboard date. Opening Recipes only previews the list. Change a planned meal and check that a saved list keeps its purchases until you review the changes.
- **v0.7.285** adds Restock in Pantry when stock is low. Enter how much you want to buy in the displayed units. Leave any unwanted lines blank. Review the amounts and week, then confirm. Items already on that list are marked and skipped. The new entries appear in Shopping list and your stock remains unchanged. If the list or inventory changes during review, check the updated quantities before confirming again.

## Make it your dashboard

- **v0.7.286** adds five layouts under **Dashboard → Edit**. Choose Nutrition, Minimal, Fitness, Health or Kitchen. Tap **Apply layout**, fine-tune the cards and shortcuts, then **Save changes**. Back out without saving to keep the previous layout.
- **v0.7.287** adds direct shortcuts for Pantry and New recipe. Kitchen pins Recipes, Pantry and Shopping. To pin New recipe instead, tap one of the names under **Bottom shortcuts**, select **New recipe** and save. Other destinations remain in **•••**. Restoring an Android backup restores your saved layout.

## Android home screen

Touch and hold an empty area of the phone’s home screen. Select **Widgets → CalorieContext**, then place either or both widgets. Give them at least four columns. Finish first-time setup in the app before using quick actions.

- **v0.7.288 · Quick add** occupies one row. Log food, Scan and Check in open the app for today. The water button adds the displayed amount directly. Use Undo to reverse the last widget addition while it is available. A subsequent change to the log invalidates the undo. You can always open today’s water log in the app to review entries.
- **v0.7.289 · Daily overview** occupies two rows. Tap **Show today’s totals** to see calories, macros and water. Only logged food counts. Planned meals and a different date selected in the app do not change the widget’s day. Tap the title to open today. Use the refresh arrow after a date or time change if your launcher hasn’t refreshed yet.
- **v0.7.290 · Privacy and refresh** keeps totals hidden by default. Use the eye to hide them again or change **Show widget totals** in Dashboard settings and save. This choice applies to all Daily overview widgets on this device and stays out of diary backups. Return to the home screen after changing a meal, water units or the theme to check the update. If a form is already open in the app, finish or cancel it before retrying a widget shortcut.

## Checks for this build

Run `dotnet run --project tests/DiaryReports.Tests -c Release` for the diary, shopping, restock, dashboard, widget totals and backup regression tests. Check the two widgets on your own launcher as well. Available space varies with the grid and text size.
