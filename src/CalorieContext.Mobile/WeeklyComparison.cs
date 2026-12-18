namespace CalorieContext.Mobile;

// Both the interactive editor and the weekly preview use the same target scale.
// Update existing views during a drag instead of rebuilding a layout per tick.
public sealed class WeeklyComparison : ContentView
{
    private readonly VerticalStackLayout rows = new() { Spacing = 10 };
    private readonly List<MetricRow> metrics = [];
    private readonly Grid header = Columns();

    public WeeklyComparison()
    {
        string[] titles = ["Nutrient", "Before", "After", "Change"];
        for (int i = 0; i < titles.Length; i++)
            header.Add(new Label { Text = titles[i], FontSize = 13,
                HorizontalTextAlignment = i == 0 ? TextAlignment.Start : TextAlignment.End }, i, 0);
        rows.Add(header);
        Content = rows;
    }

    internal void UsePlanLabels()
    {
        ((Label)header.Children[1]).Text = "Planned";
        ((Label)header.Children[2]).Text = "Actual";
    }

    private static Grid Columns() => new()
    {
        ColumnSpacing = 5, RowSpacing = 2,
        ColumnDefinitions =
        {
            new ColumnDefinition { Width = new GridLength(1.32, GridUnitType.Star) },
            new ColumnDefinition { Width = GridLength.Star }, new ColumnDefinition { Width = GridLength.Star },
            new ColumnDefinition { Width = GridLength.Star }
        }
    };

    internal void Show(WeekAverage[] values)
    {
        if (metrics.Count != values.Length || metrics.Where((m, i) => m.Metric != values[i].Metric).Any())
        {
            while (rows.Children.Count > 1) rows.Children.RemoveAt(rows.Children.Count - 1);
            metrics.Clear();
            foreach (var value in values)
            {
                var row = new MetricRow(value);
                metrics.Add(row);
                rows.Add(row.Grid);
            }
        }
        for (int i = 0; i < values.Length; i++) metrics[i].Show(values[i]);
    }

    private sealed class MetricRow
    {
        internal Grid Grid { get; } = Columns();
        internal string Metric { get; }
        private readonly Label basis = new() { FontSize = 12 };
        private readonly Label before = Number(false), after = Number(true), delta = Number(true);
        private readonly Label goal = new() { FontSize = 12 };
        private readonly ProgressBar oldBar = Bar(), newBar = Bar();

        internal MetricRow(WeekAverage value)
        {
            for (int i = 0; i < 3; i++) Grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Metric = value.Metric;
            Grid.Add(new Label { Text = Metric, FontSize = 14, FontAttributes = FontAttributes.Bold }, 0, 0);
            Grid.Add(basis, 0, 1);
            Grid.Add(before, 1, 0);
            Grid.Add(after, 2, 0);
            Grid.Add(delta, 3, 0);
            Grid.Add(oldBar, 1, 1);
            Grid.Add(newBar, 2, 1);
            Grid.Add(goal, 0, 2);
            Microsoft.Maui.Controls.Grid.SetColumnSpan(goal, 4);
            oldBar.SetDynamicResource(ProgressBar.ProgressColorProperty, "WaterAccent");
        }

        internal void Show(WeekAverage value)
        {
            basis.Text = value.Basis;
            before.Text = value.Before;
            after.Text = value.After;
            delta.Text = value.Change;
            oldBar.IsVisible = newBar.IsVisible = goal.IsVisible = value.Closer.HasValue;
            string tone = value.Closer switch { >= .005 => "MealProteinText", <= -.005 => "MealCarbsText", _ => "Accent" };
            delta.SetDynamicResource(Label.TextColorProperty, tone);
            if (value.Target is not > 0 || value.Closer == null) return;
            goal.Text = value.TargetText;
            goal.SetDynamicResource(Label.TextColorProperty, tone);
            newBar.SetDynamicResource(ProgressBar.ProgressColorProperty, tone);
            oldBar.Progress = Math.Clamp(value.Old!.Value / value.Target.Value, 0, 1);
            newBar.Progress = Math.Clamp(value.New!.Value / value.Target.Value, 0, 1);
        }

        private static Label Number(bool bold) => new()
        {
            FontSize = 14, HorizontalTextAlignment = TextAlignment.End,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None
        };

        private static ProgressBar Bar()
        {
            var bar = new ProgressBar { HeightRequest = 6, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
            bar.SetDynamicResource(BackgroundColorProperty, "ProgressTrack");
            return bar;
        }
    }
}
