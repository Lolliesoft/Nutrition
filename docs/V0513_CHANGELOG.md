# CalorieContext v0.5.13

## Saved Meals

- Choose **Saved Meals** on the ribbon and select **Save from diary**. Pick a populated meal or snack on the selected date and give it a name. The diary row menu offers the same action. A combined snack heading offers each populated snack time.
- Select a saved meal to see its foods, portions, and Calories. Rename or delete it from the library.
- Go to a diary date and select **Add to diary**, or drag the saved meal to a diary section. One portion copies the recorded quantities and nutrition. Fractional and multiple portions scale each food together. CalorieContext appends the foods as separate, editable entries.
- Saved meals are stored in `diary.sqlite` with the original serving labels, nutrient values, and available food references.

## Print diary

- The ribbon button sizes to fit the full **Print diary** label.

## Windows smoke test

1. Log two foods for breakfast, including a fractional quantity and a food with an unknown nutrient. Save breakfast from its diary heading. Check the food names, servings, quantities, and Calories in **Saved Meals**.
2. Select another date. Add half a portion to lunch and verify that both foods appear with half the original quantities and nutrient totals. Drag the same saved meal into another section and add one portion.
3. Rename the saved meal, reopen the app, and find it under the new name. Delete it and verify the copied foods on both diary dates.
4. Select **Display all snacks together** and add foods to two snack times. Save one through the combined snack heading, then drop the saved meal onto the heading and choose a snack time.
5. Check the full **Print diary** label and open preview from the ribbon and with **Ctrl+P**. Repeat in Dark mode and with Windows display scaling enabled.
