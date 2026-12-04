# CalorieContext v0.5.15

## Nutrition Facts

- **Edit diary entry** shows Nutrition Facts for the amount you are about to log. Change the serving or enter a fractional quantity to update the preview. The original calorie amount appears above the label.
- **View food details…** shows Nutrition Facts for one serving of the size selected in the library. Food source, GTIN, and publication date appear when available.
- The dialog shown when dragging a food to the diary also displays Nutrition Facts for the quantity being added.
- Dashes mark unavailable amounts. The **% Daily Value** column stays blank for current foods.

## Windows smoke test

1. Right-click a diary food and open **Edit diary entry**. Change its quantity to 0.5 and select a different serving size. Check the serving size and nutrient amounts in the label, then apply and reopen the entry.
2. Open a diary entry that still uses its original serving. Try an invalid quantity, then cancel. Check that the original entry is intact.
3. From **Foods**, right-click a search result and select **View food details…**. Try a second serving, a custom food, and a favorite. Check that the label shows one serving, even when the main pane has a different quantity.
4. Drag a food into a diary meal and change the quantity in the add dialog. Check the preview before confirming.
5. Try the labels in light and dark mode. Scroll on a short window and check that the dialog buttons stay visible.
