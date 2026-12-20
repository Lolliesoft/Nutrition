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

    internal event EventHandler<DiaryNutrient>? OpenNutrient;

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
            if (OpenNutrient != null && total.Balance is { Target: { } target } progress)
            {
                var caption = new Label { Text = $"{(target.Maximum ? "Limit" : "Goal")} {progress.Amount(target.Amount)}", FontSize = 12 };
                caption.SetDynamicResource(StyleProperty, "Caption");
                if (progress.Fraction is double ratio)
                {
                    var bar = new ProgressBar { Progress = ratio, HeightRequest = 6, Margin = new Thickness(0, 3) };
                    string tint = progress.Met == true ? "MealProteinText" : target.Maximum ? "HealthAlert" : "MealCarbsText";
                    bar.SetDynamicResource(ProgressBar.ProgressColorProperty, tint);
                    bar.SetDynamicResource(ProgressBar.BackgroundColorProperty, "ProgressTrack");
                    AutomationProperties.SetIsInAccessibleTree(bar, false);
                    cell.Add(bar);
                }
                cell.Add(caption);
                if (progress.Complete)
                {
                    var status = new Label { Text = progress.Status, FontSize = 12 };
                    status.SetDynamicResource(Label.TextColorProperty,
                        target.Maximum && progress.Met == false ? "HealthAlert" : "Accent");
                    cell.Add(status);
                }
            }
            if ((total.Coverage ?? (OpenNutrient == null ? total.Contribution : null)) is string coverage)
            {
                var note = new Label { Text = coverage, FontSize = 11 };
                note.SetDynamicResource(StyleProperty, "Caption");
                AutomationProperties.SetIsInAccessibleTree(note, false);
                cell.Add(note);
            }
            if (OpenNutrient == null)
            {
                SemanticProperties.SetDescription(amount, total.Description + " " + total.Contribution);
                this.Add(cell, index, 0);
                continue;
            }
            var tile = new Grid { MinimumHeightRequest = 48 };
            cell.InputTransparent = true;
            name.Text += "  ›";
            var action = new Button
            {
                Text = "", Padding = 0, BackgroundColor = Colors.Transparent, BorderWidth = 0,
                AutomationId = $"DiaryGoal{total.Nutrient.Id}", MinimumHeightRequest = 48
            };
            SemanticProperties.SetDescription(action, $"{total.Description} {total.Balance?.Target?.Label} " +
                $"{total.Balance?.Status}. Show contributions and food ideas.");
            foreach (var child in cell.Children.OfType<View>()) AutomationProperties.SetIsInAccessibleTree(child, false);
            action.Clicked += (_, _) => OpenNutrient?.Invoke(this, total.Nutrient);
            tile.Add(cell);
            tile.Add(action);
            this.Add(tile, index, 0);
        }
    }
}
