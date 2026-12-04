# CalorieContext v0.5.11

## Charts & reports

- **Overview** plots food Calories and net logged Calories. It shows the current base target when configured and averages daily values across days with a recorded total for each measure.
- **Breakdown** shows carbohydrate, protein, and fat as shares of energy derived from those macros. It opens with the selected day and the trailing seven days. Choose a longer period to change the second chart or compare two equal periods. Each chart reports how many days had complete totals for all three macros.
- **Daily summary** uses the ending date and shows all ten tracked nutrients for the day and each logged meal, including older meals such as Snacks.
- **Nutrients** charts any tracked nutrient and shows the current target if configured. **Steps** and **Water** use saved check-ins and diary cups. **Weight** shows saved measurements in pounds and a trailing seven-day moving average within the selected period.
- **Exercise** switches between duration and stacked Calories. The Calories bars show contributions from active and total or unknown-basis entries. **Exercise & water** has an **Exercise charts** shortcut and the existing **7-day report** table.
- Use **7 days**, **2 weeks**, **1 month**, **3 months**, **1 year**, or custom dates. **Compare previous period** aligns the dates in the immediately preceding period by position. Move the pointer or use **Left**, **Right**, **Home**, and **End** with the chart focused to see each date and its values.

## Export and print

PDF, PNG, and print show the selected report with its chart or meal totals. PDF pages use a light landscape layout. CSV contains the selected view's underlying values and dates, including both periods when comparison is enabled. Select **Daily values** below a chart for an on-screen table. Ranges longer than 366 days show dates with at least one value in the table and CSV.

Missing totals leave gaps in charts and blank cells in CSV. Explicit zeros are included in reports and averages. Weight lines connect saved measurements across gaps. Target lines use your current settings. Net logged Calories are food Calories minus exercise Calories logged in the diary.

## Windows smoke test

1. Select a diary date with a saved meal. Open **Charts & reports** and check that Overview ends on that date. Change the period, enter a custom range, and compare with the preceding period.
2. Verify a skipped day and a recorded zero in a chart and its daily values table. Use the arrow keys on a focused chart and check that the comparison readout shows the preceding dates.
3. Check **Daily summary** and **Breakdown** against logged meals. Switch nutrients, view Exercise duration and Calories, and open Steps, Weight, and Water.
4. Export PDF, CSV, and PNG and check that the visible report's data and dates match. Open Print to check the selected printer or print to a local PDF.
5. Try Light and Dark mode with the CalorieContext, Ocean, and Plum themes. Reopen the report from **Exercise & water** and verify the seven-day table is still available.

Run the report data regression suite with `dotnet run --project tests/DiaryReports.Tests`.
