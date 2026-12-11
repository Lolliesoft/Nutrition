namespace CalorieContext.Mobile;

internal sealed class DiaryTotalsRow : Grid
{
    private static readonly string[] AmountColors = ["MealProteinText", "MealCarbsText", "MealFatText"];

    public static readonly BindableProperty TotalsProperty = BindableProperty.Create(
        nameof(Totals), typeof(IReadOnlyList<DiaryNutrientTotal>), typeof(DiaryTotalsRow),
        propertyChanged: (view, _, _) => ((DiaryTotalsRow)view).Render());

    public IReadOnlyList<DiaryNutrientTotal>? Totals
    {
        get => (IReadOnlyList<DiaryNutrientTotal>?)GetValue(TotalsProperty);
        set => SetValue(TotalsProperty, value);
    }

    public DiaryTotalsRow()
    {
        ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star), new(GridLength.Star)];
        ColumnSpacing = 8;
        IsVisible = false;
    }

    private void Render()
    {
        Children.Clear();
        IsVisible = Totals is { Count: > 0 };
        if (Totals is not { } totals)
            return;

        for (int index = 0; index < totals.Count; index++)
        {
            var total = totals[index];
            var name = new Label { Text = total.Name, FontSize = 13 };
            name.SetDynamicResource(StyleProperty, "Caption");
            AutomationProperties.SetIsInAccessibleTree(name, false);
            var amount = new Label { Text = total.Amount, FontSize = 14, FontAttributes = FontAttributes.Bold };
            string color = total.Nutrient.Name switch
            {
                "Protein" => "MealProteinText",
                "Carbs" => "MealCarbsText",
                "Fat" => "MealFatText",
                _ => AmountColors[index % AmountColors.Length]
            };
            amount.SetDynamicResource(Label.TextColorProperty, color);
            SemanticProperties.SetDescription(amount, total.Description);
            var cell = new VerticalStackLayout { Spacing = 1, Children = { name, amount } };
            if (total.Coverage is string coverage)
            {
                var note = new Label { Text = coverage, FontSize = 11 };
                note.SetDynamicResource(StyleProperty, "Caption");
                AutomationProperties.SetIsInAccessibleTree(note, false);
                cell.Add(note);
            }
            this.Add(cell, index, 0);
        }
    }
}
