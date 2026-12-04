# CalorieContext v0.3.5

## Changes
- Added timer-based pixel scrolling in the diary viewport during food/exercise drag, accelerating toward its top and bottom edges. Scrolling pauses outside the viewport or in the middle and stops before a drop dialog opens, on cancellation, or on window close. The drop target is re-evaluated as the list moves.
- Moved the date and navigation from the top-right application header to a blue header over the left diary. Full weekday and abbreviated month match the original reference (e.g. Saturday, 28 Nov 2026). Added a popup calendar, with Escape to close, and previous/today/next navigation. Export remains on the ribbon.
- Kept the local database path and schema unchanged.

## Windows smoke test
1. Open CalorieContext.sln, restore, build, run. Verify date header on all three diary tabs and at normal/minimum window sizes.
2. Drag a food near the bottom edge of the visible diary list and hold still until Dinner is visible. Move to Dinner, release, confirm serving. Check it appears only in Dinner on the selected date.
3. Drag toward the top edge and verify scrolling upward. Move to the middle and outside the diary to check scrolling stops; cancel with Escape. Verify no item is added and highlights clear.
4. Drag an exercise from the library to the Exercises section using auto-scroll. Verify confirmation dialog, correct destination, and no scrolling behind the dialog.
5. Click Calendar, pick a different date, verify header/entries/targets update. Test previous, next, Today, Escape and outside-click dismissal. Verify date changes scroll the diary to the top.
6. Verify keyboard Delete, search, and existing saved diary entries and settings.

Static tests only were run in this environment. WPF/Windows runtime tests must be performed on Windows.
