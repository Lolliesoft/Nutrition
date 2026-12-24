namespace CalorieContext.Mobile;

internal sealed class DiaryTotalsRow : ContentView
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
    private bool stacked;
    private bool resizeQueued;

    public DiaryTotalsRow()
    {
        IsVisible = false;
        SizeChanged += (_, _) =>
        {
            // Replacing children during Android's arrange pass can leave all
            // three tiles in the first column until the next navigation.
            if (resizeQueued || Width <= 0 || Totals is not { Count: > 0 } rows || stacked == Stack(rows.Count)) return;
            resizeQueued = true;
            Dispatcher.Dispatch(() =>
            {
                resizeQueued = false;
                if (Width > 0 && Totals is { Count: > 0 } current && stacked != Stack(current.Count)) Render();
            });
        };
    }

    private bool Stack(int count)
    {
        var config = global::Android.App.Application.Context.Resources?.Configuration;
        bool meal = OpenNutrient == null;
        double width = Width > 0 ? Width : (config?.ScreenWidthDp ?? 360) - (meal ? 96 : 46);
        return DiaryMetricLayout.Stack(width, config?.FontScale ?? 1, count, meal);
    }

    private void Render()
    {
        IsVisible = Totals is { Count: > 0 };
        if (Totals is not { Count: > 0 } totals)
        {
            Content = null;
            return;
        }

        stacked = Stack(totals.Count);
        // Build the replacement off-screen. A vertical stack lets every tile
        // measure its actual wrapped height independently at large text sizes.
        var columns = new Grid { ColumnSpacing = 8 };
        var rows = new VerticalStackLayout { Spacing = 8 };
        if (!stacked)
            for (int i = 0; i < totals.Count; i++) columns.ColumnDefinitions.Add(new(GridLength.Star));
        void AddTile(View view, int index)
        {
            if (stacked) rows.Add(view);
            else columns.Add(view, index, 0);
        }

        for (int index = 0; index < totals.Count; index++)
        {
            var total = totals[index];
            var name = new Label { Text = total.Name, FontSize = 13 };
            name.SetDynamicResource(StyleProperty, "Caption");
            AutomationProperties.SetIsInAccessibleTree(name, false);
            var amount = new Label { Text = total.Amount, FontSize = OpenNutrient == null ? 14 : 16, FontAttributes = FontAttributes.Bold };
            string color = total.Nutrient.Name switch
            {
                "Protein" => "MealProteinText",
                "Carbs" => "MealCarbsText",
                "Fat" => "MealFatText",
                _ => AmountColors[index % AmountColors.Length]
            };
            amount.SetDynamicResource(Label.TextColorProperty, color);
            SemanticProperties.SetDescription(amount, total.Description);
            var cell = new VerticalStackLayout { Spacing = OpenNutrient == null ? 1 : 3 };
            if (stacked)
            {
                var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
                amount.HorizontalTextAlignment = TextAlignment.End;
                name.VerticalOptions = LayoutOptions.Center;
                line.Add(name);
                line.Add(amount, 1);
                cell.Add(line);
            }
            else
            {
                cell.Add(name);
                cell.Add(amount);
            }
            if (OpenNutrient != null && total.Balance is { Target: { } target } progress)
            {
                // Keep the target beside its balance on a narrow dashboard tile.
                string goal = $"{(target.Maximum ? "Limit" : "Goal")} {progress.Amount(target.Amount)}";
                bool inline = stacked && total.DailyStatus != null;
                var caption = new Label { Text = inline ? $"{goal} · {total.DailyStatus}" : goal,
                    FontSize = stacked ? 11 : 12 };
                caption.SetDynamicResource(StyleProperty, "Caption");
                if (DashboardBar.NutrientProgress(progress) is { } bar) cell.Add(bar);
                cell.Add(caption);
                if (total.DailyTarget is { } daily)
                {
                    var origin = new Label { Text = daily.Origin, FontSize = 11 };
                    origin.SetDynamicResource(StyleProperty, "Caption");
                    cell.Add(origin);
                }
                bool over = progress.OverLimit;
                if (over) amount.SetDynamicResource(Label.TextColorProperty, "HealthAlert");
                if (inline && over) caption.SetDynamicResource(Label.TextColorProperty, "HealthAlert");
                if (!inline && total.DailyStatus is string statusText)
                {
                    var status = new Label { Text = statusText, FontSize = 12 };
                    status.SetDynamicResource(Label.TextColorProperty, over ? "HealthAlert" : "Accent");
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
                AddTile(cell, index);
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
            SemanticProperties.SetDescription(action, total.DailyDescription);
            SemanticProperties.SetHint(action, "Show food contributions and manage the daily target.");
            AutomationProperties.SetIsInAccessibleTree(amount, false);
            foreach (var child in cell.Children.OfType<View>()) AutomationProperties.SetIsInAccessibleTree(child, false);
            action.Clicked += (_, _) => OpenNutrient?.Invoke(this, total.Nutrient);
            tile.Add(cell);
            tile.Add(action);
            AddTile(tile, index);
        }
        Content = stacked ? rows : columns;
    }
}
