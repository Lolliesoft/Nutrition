# CalorieContext v0.5.12

## Food diary

- Fibre joins Calories, protein, carbs, fat, and sodium in the default diary columns. All ten tracked nutrients are available from **Diary layout** or the column header menu. A dash means a nutrient value is unknown. Recorded zeros display as zero.
- **Customize columns** controls visibility and order. Right-click a nutrient header for the hide and replace actions. Drag headers to reorder or resize columns directly. **Fit columns to pane** clears manual widths and sizes columns to the pane, with horizontal scrolling when their minimum widths exceed the available space. The food and serving column stays pinned.
- Meal subtotals and the daily total use the same columns as the food rows. The layout is saved to `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary-layout.json`.
- **Display all snacks together** places all timed and legacy untimed snacks in one section. **Group snacks between meals** shows timed snacks in diary order. **Group snacks after meals** shows the three main meals followed by the timed snack sections. Both timed layouts show existing untimed snacks in their own section. Dropping food on a combined snack section offers a meal choice.

## Print diary

- Use **Print diary** on the ribbon, the diary layout menu, or **Ctrl+P**. The selected diary day opens in a live preview. Choose a date range, use the page arrows, or enter a page number.
- Select any nutrient columns, Letter or A4 paper, and portrait or landscape. Choose **Daily summary only** to omit individual food and exercise rows. **Skip empty days** skips dates with no food or selected exercise or water data. A saved zero is included.
- Exercise totals can include duration, Calories logged, and net logged Calories. Water shows the saved number of cups. The preview, printer output, and image-based PDF use the same monochrome page layout and pagination. Long days continue onto additional pages.

## Windows smoke test

1. Open a day with known fibre, an unknown nutrient, and a recorded zero. Check the rows, meal subtotals, and daily totals. Add and replace columns, drag a header and a divider, then reopen the app and check the saved layout.
2. Show all ten nutrients at a narrow window width. Scroll horizontally to check the pinned food column and aligned totals. Use **Fit columns to pane** and **Restore default columns**.
3. Switch through all three snack layouts on a day with timed and untimed snacks. Drag a food onto the combined section and choose a time. Edit the serving and check the updated totals. Drag an activity into **Exercises** and verify its row opens for editing.
4. Open print preview with **Ctrl+P**. Check a date range with an empty day and a long day. Test summary-only, exercise, water, and the nutrient selection. Save a PDF and verify pagination and page size for Letter portrait and A4 landscape.
5. Check the diary and print preview in both Light and Dark modes with the CalorieContext, Ocean, and Plum themes.

Run the diary layout and report data checks with `dotnet run --project tests/DiaryReports.Tests`.
