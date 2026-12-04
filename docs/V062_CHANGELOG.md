# CalorieContext v0.6.2 — Personalized Health Dashboard

## Health Dashboard

- Open **Tools → Health Dashboard** for the conditions enabled in **Health Advisor**. Each view shows the selected diary day at a glance, with 7-, 14-, 30-, and 90-day trends and a daily table. Select a row and choose **Open diary date** to inspect its entries.
- Fatty liver shows saturated fat, added sugars, and total sugars. Kidney stones shows sodium, calcium, estimated oxalate, and logged water. Cardiovascular health shows sodium, saturated fat, dietary cholesterol, and fiber. Diabetes shows carbohydrates, added sugars, and fiber. High blood pressure shows sodium.
- The chart uses your current targets from **Health Advisor** and the diary targets for fiber and water. Daily target statuses appear when the logged data for that metric is complete. Separate chart markers identify partial subtotals. The table shows entry coverage for each day.
- The digestive tolerance, acid reflux, and lactose intolerance views show how often logged foods match your current **Problem Foods** list. The coverage count shows how many diary entries carry a food link. Digestive tolerance also shows fiber.

## USDA ingredient lists

- Installing or refreshing USDA data adds available ingredient lists and market information to the exact branded product records. For an installed release, **Tools → Update database → Import USDA ingredients and product details from ZIP…** accepts the matching saved USDA CSV ZIP and reads its product details. [USDA CSV downloads](https://fdc.nal.usda.gov/download-datasets/) · [USDA field definitions](https://fdc.nal.usda.gov/docs/Download_Field_Descriptions_Oct2020.pdf#page=3)
- **View food details…** shows the product market and a collapsible **Ingredients** section. **Add Food** can use the list for calcium oxalate, acid reflux, and lactose ingredient checks. Each barcode version keeps its own label. Enter a package list with **Food label…** to override the imported text for that record.
- The bundled catalog is the compact starter catalog. Branded ingredient coverage depends on the USDA data you import. Numeric oxalate estimates continue to come from measured values for matched foods. Ingredient text supports review of a mixed food while its oxalate amount can remain unknown.
