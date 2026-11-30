# Windows smoke test — v0.3

1. Close v0.2; copy `%LOCALAPPDATA%\NutritionDiaryRebuilt\diary.sqlite` to a backup. Extract v0.3 into a new folder. Open NutritionDiary.sln, restore, build, launch. Confirm old diary entries and calorie target persist.
2. Foods tab, clear search: confirm 18 top-level categories. Expand Nuts, Seeds, Fruits, Vegetables, Juices and then its subcategories; select a food and verify serving list. Search banana; drag a result onto Lunch, cancel once (no entry), then confirm a serving. Verify totals and persistence after restart. Favorites only should find the favorite.
3. Exercise tab: expand Common Exercises, Aerobics and Walking. Drag an activity to Exercises (left Food diary tab). Confirm duration and manually supplied calories; check that minutes and kcal update; test cancellation, editing and deletion. Exercise should not drop on a food section; food should not drop on Exercises.
4. Custom Exercises: create Test walk at 4 kcal/min; select it and drag it to Exercises. Set 20 min and expect 80 kcal; uncheck automatic rate and override. Save, edit the custom definition, then delete it; the logged 80 kcal entry must remain. Test favorite and restart. Custom Foods tab should still show existing custom foods and allow creation.
5. Targets: set your own test budgets, e.g. 500 kcal and 40 g carbs, fibre minimum 25 g, exercise 30 min, fluid 6 cups; see bars, water +/- and status. Exceed a budget and check the over-budget label. Blank a target and check it is unset. Restart and check targets persist. (Test values are not suggested dietary goals.)
6. Ribbon: Diary, Check-in, Exercise log, Copy day, Edit, Delete, New Food, New Exercise, Export and Help should work. Test previous/next date. Validate that legacy Snacks entries still appear. Verify CSV opens correctly.

Static tests are not a substitute for these Windows runtime tests.
