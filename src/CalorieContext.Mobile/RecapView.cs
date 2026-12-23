namespace CalorieContext.Mobile;

// Keep details inline so returning to a different statistic never loses the week.
internal sealed class RecapView : VerticalStackLayout
{
    internal string IdPrefix { get; init; } = "Recap";
    private string? expanded;
    private bool opening;
    private Action<bool>? collapse;

    internal void Show(RecapStat[] rows, Func<DateOnly, Task> open)
    {
        Clear();
        collapse = null;
        foreach (var row in rows)
        {
            if (Children.Count > 0)
            {
                var divider = new BoxView { HeightRequest = 1, Opacity = .7 };
                divider.SetDynamicResource(BoxView.ColorProperty, "Divider");
                this.Add(divider);
            }
            var card = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(22)],
                RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 6, RowSpacing = 3,
                Padding = new Thickness(0, 9), MinimumHeightRequest = 56 };
            card.Add(new Label { Text = row.Name, FontAttributes = FontAttributes.Bold });
            var value = new Label { Text = row.Value, FontAttributes = FontAttributes.Bold };
            value.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
            card.Add(value, 1);
            var note = new Label { Text = row.Detail, FontSize = 13 };
            card.Add(note, 0, 1);
            Grid.SetColumnSpan(note, 3);
            var toggle = new Button { Padding = 0, MinimumHeightRequest = 0, MinimumWidthRequest = 0, FontSize = 18,
                HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill,
                AutomationId = IdPrefix + row.Name.Replace(" ", ""), BackgroundColor = Colors.Transparent };
            toggle.SetDynamicResource(Button.TextColorProperty, "Accent");
            // One button covers the whole row and exposes its contents to TalkBack.
            card.Add(toggle);
            Grid.SetColumnSpan(toggle, 3);
            Grid.SetRowSpan(toggle, 2);
            var arrow = new Label { FontSize = 18, FontAttributes = FontAttributes.Bold,
                InputTransparent = true, HorizontalTextAlignment = TextAlignment.Center };
            arrow.SetDynamicResource(Label.TextColorProperty, "Accent");
            card.Add(arrow, 2);
            this.Add(card);
            var details = new VerticalStackLayout { Spacing = 3, Padding = new Thickness(0, 0, 0, 9) };
            this.Add(details);


            void Render(bool show)
            {
                details.IsVisible = show;
                arrow.Text = show ? "⌃" : "⌄";
                SemanticProperties.SetDescription(toggle, $"{row.Name}, {row.Value}, {row.Detail}. " +
                    (show ? "Hide daily values" : "Show daily values"));
                if (!show || details.Children.Count > 0) return;
                foreach (var cell in row.Days) details.Add(DayLink(cell, open));
            }

            toggle.Clicked += (_, _) =>
            {
                expanded = expanded == row.Name ? null : row.Name;
                collapse?.Invoke(false);
                Render(expanded == row.Name);
            };
            collapse += Render;
            Render(expanded == row.Name);
        }
    }

    private View DayLink(GoalCell cell, Func<DateOnly, Task> open)
    {
        var grid = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)],
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8,
            Padding = new Thickness(9, 6), MinimumHeightRequest = 48, RowSpacing = 4 };
        var date = new Label { Text = $"{cell.Day:ddd d}", FontSize = 14, FontAttributes = FontAttributes.Bold };
        var amount = new Label { Text = cell.Detail, FontSize = 14, HorizontalTextAlignment = TextAlignment.End };
        grid.Add(date);
        grid.Add(amount, 1);
        grid.Add(new Label { Text = "›", FontAttributes = FontAttributes.Bold }, 2);
        if (cell is { Amount: double value, Target: > 0 })
        {
            var bar = new ProgressBar { Progress = Math.Clamp(value / cell.Target.Value, 0, 1), InputTransparent = true };
            bar.SetDynamicResource(ProgressBar.ProgressColorProperty, cell.Mark switch
            {
                GoalMark.Below => "WaterAccent", _ => "Accent"
            });
            grid.Add(bar, 0, 1);
            Grid.SetColumnSpan(bar, 3);
        }
        var link = new Button { BackgroundColor = Colors.Transparent, MinimumHeightRequest = 0,
            Padding = 0, AutomationId = $"{IdPrefix}Day{cell.Day:yyyyMMdd}" };
        SemanticProperties.SetDescription(link, $"{cell.Day:D}, {cell.Detail}. Open diary");
        link.Clicked += async (_, _) =>
        {
            if (opening) return;
            opening = true;
            try { await open(cell.Day); }
            finally { opening = false; }
        };
        grid.Add(link);
        Grid.SetColumnSpan(link, 3);
        Grid.SetRowSpan(link, 2);
        var result = new Border { StrokeThickness = 0, Content = grid,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 } };
        result.SetDynamicResource(BackgroundColorProperty, "CardSurface");
        return result;
    }
}
