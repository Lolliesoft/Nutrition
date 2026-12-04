# CalorieContext v0.5.17

- The shared Nutrition Facts label is up to 409 pixels wide at 100% Windows display scaling. The title, serving information, Calories and nutrient rows use larger type.
- The asterisk in **% Daily Value\*** points to the Daily Value footnote, which appears alongside the note about unavailable amounts in the gray footer. [FDA Nutrition Facts label sample](https://www.fda.gov/food/nutrition-food-labeling-and-critical-foods/nutrition-facts-label-images-download)

## Windows smoke test

1. Open **Edit diary entry**. Check that the label is 409 pixels wide at 100% display scaling. Change servings and quantity and confirm the larger numbers update and fit.
2. Open **View food details…** for a food with a long name and try the add-food preview. Check that the label fits each dialog and the **% Daily Value\*** heading lines up with the slim column on the right.
3. In light and dark mode, scroll to the gray footer and confirm that both notes are readable while the dialog buttons stay visible.
