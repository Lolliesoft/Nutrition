namespace CalorieContext.Mobile;

internal static class WatchCard
{
    internal static View Summary(ConnectedTile tile, WeightUnit unit, ActivityGoals goals, bool compact)
    {
        var info = tile.Reading.Info;
        var metric = info.Metric;
        var name = metric switch
        {
            HealthMeasure.Sleep when !compact => "Sleep · wake date",
            HealthMeasure.Weight => "Weight",
            HealthMeasure.HeartRate when compact => "Avg HR",
            HealthMeasure.RestingHeartRate when compact => "Rest HR",
            HealthMeasure.ActiveEnergy when compact => "Active",
            _ => info.Name
        };
        var value = tile.Reading.Value?.Format(metric, unit) ?? "—";
        if (compact && metric == HealthMeasure.Sleep)
            value = value.Replace(" h ", "h ").Replace(" min", "m");
        if (metric == HealthMeasure.Weight && tile.ChartDay < tile.Days[^1].Date)
            name += $" · {tile.ChartDay:MMM d}";
        if (!compact && goals.Goal(metric) is double target)
            value += $" / {ActivityGoals.Format(metric, target)}";
        var stack = new VerticalStackLayout { Spacing = 2, AutomationId = $"DashboardTile{metric}" };
        var heading = new Label { Text = name, FontSize = compact ? 11 : 12 };
        heading.SetDynamicResource(VisualElement.StyleProperty, "Caption");
        stack.Add(heading);
        stack.Add(new Label { Text = value, FontAttributes = FontAttributes.Bold, FontSize = compact ? 12 : 14 });
        if (!compact && tile.GoalProgress(goals) is double fraction)
        {
            var bar = new ProgressBar { Progress = fraction, HeightRequest = 5 };
            bar.SetDynamicResource(ProgressBar.ProgressColorProperty, "WaterAccent");
            bar.SetDynamicResource(VisualElement.BackgroundColorProperty, "Divider");
            stack.Add(bar);
        }
        SemanticProperties.SetDescription(stack, $"{info.Name} {value}. {tile.Detail(TimeZoneInfo.Local)}");
        return stack;
    }

    internal static Border Create(ConnectedTile tile, WeightUnit unit, DateOnly day,
        ActivityGoals goals, bool trends, bool changes, bool dashboard = false)
    {
        var reading = tile.Reading;
        var info = reading.Info;
        var result = HealthResultRow.Create(reading, unit);
        var grid = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)],
            ColumnSpacing = 5, RowSpacing = 2
        };
        var icon = new GlyphView { Symbol = result.Icon, WidthRequest = 17, HeightRequest = 17, VerticalOptions = LayoutOptions.Center };
        icon.SetDynamicResource(GlyphView.TintProperty, "WaterAccent");
        grid.Add(icon);
        var name = new Label { Text = result.Name, FontSize = 13, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        name.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
        grid.Add(name, 1);
        var arrow = new Label { Text = "›", FontSize = 18, VerticalOptions = LayoutOptions.Center };
        arrow.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
        if (!dashboard) grid.Add(arrow, 2);
        var amount = new Label { Text = result.Amount, FontSize = 19, FontAttributes = FontAttributes.Bold };
        grid.Add(amount, 0, 1);
        Grid.SetColumnSpan(amount, 3);
        void AddLine(View view)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new(GridLength.Auto));
            grid.Add(view, 0, row);
            Grid.SetColumnSpan(view, 3);
        }

        var description = new List<string> { result.Name, result.Amount };
        if (changes && tile.Change(unit) is { } change)
        {
            var delta = new Label { Text = change, FontSize = 13, FontAttributes = FontAttributes.Bold };
            delta.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
            AddLine(delta);
            description.Add($"{change} compared with {day.AddDays(-1):MMM d}");
        }
        int count = tile.Days.Count(d => d.Reading?.Value != null);
        if (trends && count > 0)
        {
            var graph = new GraphicsView
            {
                HeightRequest = 30, InputTransparent = true, Drawable = new WatchTrend(tile.Days, icon)
            };
            AutomationProperties.SetIsInAccessibleTree(graph, false);
            AddLine(graph);
            description.Add($"{count} of 7 days recorded");
        }
        if (tile.GoalProgress(goals) is double progress && goals.Goal(info.Metric) is double goal)
        {
            int percent = progress >= 1 ? 100 : Math.Min(99, (int)Math.Round(progress * 100));
            string target = $"Goal {ActivityGoals.Format(info.Metric, goal)} · {percent}%";
            var bar = new ProgressBar { Progress = progress, HeightRequest = 5, Margin = new Thickness(0, 3) };
            bar.SetDynamicResource(ProgressBar.ProgressColorProperty, "WaterAccent");
            bar.SetDynamicResource(VisualElement.BackgroundColorProperty, "Divider");
            AddLine(bar);
            var label = new Label { Text = target, FontSize = 12 };
            label.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
            AddLine(label);
            description.Add(target);
        }
        var detail = new Label { Text = tile.Detail(TimeZoneInfo.Local), FontSize = 12 };
        detail.SetDynamicResource(VisualElement.StyleProperty, "Caption");
        AddLine(detail);
        var card = new Border
        {
            Content = grid, Padding = new Thickness(10, 7), StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            AutomationId = dashboard ? $"DashboardTile{info.Metric}" : $"HealthTile{info.Metric}"
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, dashboard ? "CardSurface" : "WaterSurface");
        bool review = reading.State is HealthReadState.NoPermission or HealthReadState.Failed;
        description.Add(detail.Text);
        if (!dashboard) description.Add(review ? "Review Health Connect access" : "Open chart");
        SemanticProperties.SetDescription(card, string.Join(". ", description));
        return card;
    }

    // Each slot is a local date. Leave gaps where no reading was recorded, including today.
    private sealed class WatchTrend(ConnectedDay[] days, GlyphView icon) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF bounds)
        {
            if (bounds.Width < 10 || bounds.Height < 10) return;
            var values = days.Select(d => d.Reading?.Value?.Number).ToArray();
            var lower = days.Select(d => d.Reading?.Value?.Diastolic).ToArray();
            if (lower.Concat(values).Min() is not double min || lower.Concat(values).Max() is not double max) return;
            canvas.SaveState();
            canvas.FillColor = canvas.StrokeColor = icon.Tint;
            canvas.StrokeSize = 1.6f;
            Plot(values);
            if (lower.Any(n => n.HasValue)) Plot(lower);
            canvas.RestoreState();

            void Plot(double?[] points)
            {
                PointF? previous = null;
                for (int i = 0; i < points.Length; i++)
                {
                    float x = bounds.Left + 4 + (bounds.Width - 8) * i / (points.Length - 1);
                    if (points[i] is not double value)
                    {
                        previous = null;
                        continue;
                    }
                    float ratio = max == min ? 0.5f : (float)((value - min) / (max - min));
                    float y = bounds.Bottom - 5 - (bounds.Height - 10) * ratio;
                    if (previous is { } start) canvas.DrawLine(start.X, start.Y, x, y);
                    canvas.FillCircle(x, y, i == points.Length - 1 ? 3.5f : 2.3f);
                    previous = new PointF(x, y);
                }
            }
        }
    }
}
