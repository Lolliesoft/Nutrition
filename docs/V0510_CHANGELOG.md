# CalorieContext v0.5.10

## Food library

- Double-click or right-click a food to open quick actions. The same actions are available from the Menu key or **Shift+F10**. They work in category folders, search results, Favorites, Custom Foods, and individual records inside product groups.
- Add food to any of the six meals using the selected diary date, serving, and quantity. Health Advisor opens for review when enabled.
- **Copy to My Foods** opens a prefilled editor with the nutrition for one selected serving. Blank values represent unknown nutrients. Open **Edit custom food** to revise a saved copy. **View food details** shows all ten tracked nutrients and any available product metadata.
- Browse alphabetized main categories with shorter labels. Imported folders retain their source and USDA edition. Source categories such as fish sauces, non-alcoholic drinks, dairy alternatives, and fruit snacks use more specific placements. The browsing rules apply to an existing catalog when the app opens.

## Windows smoke test

1. Expand a food category, select a leaf, and set an alternate serving and a fractional quantity. Double-click the leaf, select **Add to lunch**, and verify that the selected date and meal show the expected portion and nutrients.
2. Right-click a different food in search results. Open **View food details**, then add and remove the food as a favorite. Try a result inside a product group and an item under **Favorites**. Use **Shift+F10** on a selected food and confirm the menu is keyboard navigable.
3. Copy a food to My Foods. Confirm that the editor starts with the values for one selected serving and leaves unknown values blank. Save the copy, then edit it from **Custom Foods** and confirm the change after reopening it.
4. With Health Advisor enabled, add a food from the menu and cancel the review. Repeat and save. Double-click the logged diary row to edit its portion. Try expanding categories and logging another food using drag and drop.
5. Switch between Light and Dark with the CalorieContext, Ocean, and Plum color themes. Verify the menu, focus highlight, and details dialog.
