# CalorieContext v0.7.211 · Comparing nutrition

## Install and open the report

Keep a full backup of your diary before updating. On a Samsung Galaxy, install the ARM64 test APK over v0.7.207. On Windows, close the older build, extract the entire x64 ZIP into a new folder and launch CalorieContext.exe. The Windows build uses the .NET 10 Desktop Runtime for x64 and the existing local diary.

- **Android** · Open **Progress → Targets → Monthly nutrition**.
- **Windows** · Open **Tools → Target calendar → Monthly**.

## v0.7.208 · Inspect a diary date

Open **Daily detail**. Choose a date with logged food, water or a plan. Check the meals and portions, then choose **Back to report** on Android or **Back to nutrition report** in the Windows diary. The report re-reads the diary and keeps the selected period and view. Use the paging arrows on Android to see more than ten dates. The Android day view lets you check a food, add food or log water without changing the Dashboard date.

## v0.7.209 · Find the source of missing data

Open **Missing data**, choose a nutrient and switch between the selected and comparison periods. A date lists the meal and each food without a recorded value. Select that date to review its diary. On Android, the day view also shows each food's value for the chosen nutrient.

A day counts towards a nutrient average only if every logged food on that day supplies that nutrient. For example, soup without a sodium value excludes that day's sodium total. The same day can still count for protein and calories. A recorded zero counts. An empty day adds no zeros or missing-food warnings. Water uses recorded amounts separately.

**Averages** and **Nutrients** show the count of usable days. Choose the incomplete-day link on Android or the **Gaps** count on Windows. A count of **2 / 3** means two incomplete days in the selected period and three in the comparison period.

## v0.7.210 · Compare more nutrients

**Nutrients** compares daily averages for sodium, saturated fat, cholesterol, fibre, total sugars, added sugars, trans fat, calcium, potassium, phosphorus, iron, magnesium, zinc, selenium and vitamin D. Android also stores vitamin C, vitamin B12, total folate, copper and manganese. Windows has 15 additional fields and Android has 20. These results reflect the portions stored in each diary. Older foods may lack some of these fields.

**Meal plans** continues to use calories and the three macros. **Targets** also includes water. Both compare values on matching dates within the selected period. Saved plans take priority over remaining drafts.

## v0.7.211 · Choose comparison dates

- In **Compare dates**, choose 7, 30 or 90 days for a range ending today and the same number of preceding days.
- To compare any two months, choose a start date inside each and select **Use full months from start dates**. To compare custom periods, enter four dates. Confirm with **Compare**.
- Both end dates are included. Each period can span 1–366 days. Unequal lengths, reversed chronological order between periods and overlaps are supported. A shared day counts once in each period. A period cannot end before its own start.
- **Change** is the selected daily average minus the comparison daily average. The two day counts can differ. A dash means there is no usable value.
- **Month view** restores the calendar. The current month ordinarily runs through today and compares with the same number of days of the preceding month when available.

## Export

Save the report as a PDF to include both date labels, averages, gap counts, plans, targets and daily detail. Individual foods and meal names stay in the app. The PDF still contains personal nutrition data, so review it before sharing.

## Development checks

Run `dotnet run --project tests/DiaryReports.Tests -c Release` on each branch. On Windows, `dotnet run --project tests/TargetPlanner.Smoke -c Release` exercises the planner, coverage links, report state and backup restore with temporary data. Supply a new output folder after `--` to keep synthetic screenshots and PDF examples.
