# Sharing a CalorieContext shopping list

## Android v0.7.96

Open **Meal plan → Shopping list → To buy → Grocery apps**. A search on the shopping list preselects matching items. You can change the selection, choose a single aisle, and turn quantities on or off. **Preview** shows the exact lines that **Copy** or **Share** will send. An edited amount replaces the calculated amount. Items needing review go out by name only.

- **Copy** puts one item per line on the system clipboard. A user can paste those lines into an existing list in [AnyList](https://help.anylist.com/articles/paste-items/). In AnyList, open the list and choose the paste option from the Add Item field. Check the imported names and quantities before shopping.
- **Share** opens Android’s chooser for text. The receiving app determines whether the text becomes individual items or a single note. Use **Copy** if the intended app is missing from the chooser.
- **Shopping list → Share** still offers the whole list with statuses. That menu applies across aisles and ignores the search filter.

The Grocery apps screen sends only selected item names and optional quantities. It leaves purchased items, pantry items marked Have, recipe notes, profile fields and health checks out of the export. The selection lasts while the screen is open. Shopping status stays under the user's control.

## Potential Instacart integration

Instacart provides a [shopping list page endpoint](https://docs.instacart.com/developer_platform_api/api/products/create_shopping_list_page/). It can create a link for a shopper to open, select a store and review matching products. This is a possible future step beyond sharing plain text. Bidirectional synchronization of purchases or stock would need a separate design and validation.

A pilot would need [API access](https://docs.instacart.com/developer_platform_api/api/overview/) and [production approval](https://docs.instacart.com/developer_platform_api/guide/concepts/launch_activities/approval_process/). Keep the bearer key in a service controlled by the project. Give users a preview and an explicit send action. Limit the request to the selected ingredients and supported units, discard outgoing requests after use, and keep the offline copy option available when the service is unavailable. Test ambiguous units, unsupported locations and product substitutions before launch.

This release uses the clipboard and Android’s chooser. It contains no retailer credentials, hosted service, shopping account connection or automatic purchase logic.
