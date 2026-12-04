# CalorieContext v0.5.20

## Food diary

- Food names and servings sit 20 pixels farther in than their meal headers at 100% Windows display scaling. The nutrient columns align with each meal's totals.
- Meal headers use the active theme's heading color. Slightly smaller diary text and tighter rows make room for more entries.

## Application menu

- **File** opens print preview, exports the selected diary date as CSV, and exits CalorieContext.
- **Edit** opens the selected entry, removes it, or copies food entries from another date.
- **View** opens the food diary and Saved Meals and includes diary layout, charts and reports, and appearance.
- **Tools** opens daily targets, Health Advisor, and the food database updater. **Help** shows the app's help and version.

## Windows smoke test

1. Add a food and drag a saved meal into the diary. Confirm both use the same indentation and their nutrients align with the headings.
2. Check the meal tint and selected rows in light and dark mode. Resize the window and check that long food names still show their tooltips.
3. Open **File** with **Alt+F** and choose **Print diary…**. Repeat with **Ctrl+P**. Open **View** and try **Saved Meals** and the **Diary layout** submenu.
4. Select a food and open **Edit → Edit selected entry…**. Check that the edit and remove commands are disabled when a meal heading is selected.
