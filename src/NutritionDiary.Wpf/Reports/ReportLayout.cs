using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NutritionDiary.Wpf;

internal static class ReportLayout
{
    static readonly double[] MealColumnWidths = [100, 55, 74, 58, 49, 71, 60, 68, 83, 69, 61, 73];

    public static FrameworkElement Create(ReportViewData report, bool interactive)
    {
        var content = new StackPanel();
        content.Children.Add(Text(report.Title, 26, bold: true));
        content.Children.Add(Text(report.Dates, 13, muted: true, margin: new(0, 3, 0, 12)));

        if (report.Cards.Length > 0)
        {
            var cards = new UniformGrid { Rows = 1, Margin = new(0, 0, 0, 12) };
            foreach (var item in report.Cards)
            {
                var stat = new StackPanel();
                stat.Children.Add(Text(item.Label, 12, muted: true));
                stat.Children.Add(Text(item.Value, 23, bold: true, margin: new(0, 2, 0, 1)));
                if (item.Detail.Length > 0) stat.Children.Add(Text(item.Detail, 11, muted: true));
                var card = Panel(stat);
                card.Padding = new(10, 8, 10, 8);
                if (cards.Children.Count < report.Cards.Length - 1) card.Margin = new(0, 0, 7, 0);
                cards.Children.Add(card);
            }
            content.Children.Add(cards);
        }

        if (report.Trend is { } trend) content.Children.Add(Panel(Trend(trend, interactive)));
        if (report.Macros is { } macros) content.Children.Add(Macros(macros));
        if (report.Summary is { } summary)
        {
            var body = new StackPanel();
            body.Children.Add(Text("Meal totals", 17, bold: true, margin: new(0, 0, 0, 8)));
            body.Children.Add(interactive ? DataTable(summary, mealSummary: true) : PaperTable(summary));
            content.Children.Add(Panel(body));
        }

        if (interactive && report.Trend is { } tableTrend)
        {
            var table = new Expander { Header = "Daily values", Margin = new(0, 7, 0, 0) };
            table.Expanded += (_, _) =>
            {
                if (table.Content is not null) return;
                var body = new StackPanel { Margin = new(0, 6, 0, 0) };
                if (tableTrend.Range.Days > 366)
                    body.Children.Add(Text("This table shows dates with at least one recorded value.", 12, muted: true, margin: new(0, 0, 0, 6)));
                var values = DataTable(tableTrend.Table(), mealSummary: false);
                values.MaxHeight = 275;
                body.Children.Add(values);
                table.Content = body;
            };
            content.Children.Add(table);
        }
        content.Children.Add(Text(report.Note, 12, muted: true, margin: new(1, 10, 1, 0)));
        return content;
    }

    static FrameworkElement Trend(ReportTrend trend, bool interactive)
    {
        var panel = new StackPanel();
        var legend = new WrapPanel { Margin = new(2, 0, 0, 9) };
        foreach (var series in trend.Series.Where(series => series.Style != PlotStyle.TableOnly))
            legend.Children.Add(Swatch(series.Label, series.BrushKey, series.Style));
        panel.Children.Add(legend);

        var chart = new ReportChart(trend, interactive);
        panel.Children.Add(chart);
        if (interactive)
        {
            const string instruction = "Point at the chart or use the arrow keys to see daily values.";
            var readout = Text(instruction, 12, muted: true, margin: new(2, 5, 2, 0));
            readout.MinHeight = trend.Previous.HasValue ? 33 : 17;
            panel.Children.Add(readout);

            string Describe(int offset, ReportRange range, bool prior) => $"{range.DateAt(offset):ddd, MMM d, yyyy}   " +
                string.Join("   ·   ", trend.Series.Where(series => series.IsPrevious == prior).Select(series =>
                    $"{series.Label} {ReportViews.Format(series.ValueAt(offset), trend.Unit)}"));

            chart.CursorChanged += offset =>
            {
                readout.Text = offset is int day ? Describe(day, trend.Range, false) : instruction;
                if (offset is int priorDay && trend.Previous is ReportRange previous)
                    readout.Text += Environment.NewLine + Describe(priorDay, previous, true);
            };
        }
        return panel;
    }

    static FrameworkElement Macros(MacroReport[] reports)
    {
        var grid = new UniformGrid { Rows = 1 };
        foreach (var report in reports)
        {
            var b = report.Breakdown;
            var body = new StackPanel();
            body.Children.Add(Text(report.Title, 17, bold: true));
            body.Children.Add(Text(report.Range.Label, 12, muted: true, margin: new(0, 2, 0, 6)));
            body.Children.Add(new ReportChart(report));

            foreach (var (label, value, brush) in new[] { ("Carbs", b.Carbs, "Accent"), ("Protein", b.Protein, "InfoText"), ("Fat", b.Fat, "WarningText") })
            {
                var row = new DockPanel { Margin = new(0, 2, 0, 2) };
                string share = b.Calories > 0 ? $"{value / b.Calories:P1}" : "—";
                var stat = Text(share, 13, bold: true);
                DockPanel.SetDock(stat, Dock.Right);
                row.Children.Add(stat);
                row.Children.Add(Swatch(label, brush, PlotStyle.Bar));
                body.Children.Add(row);
            }
            body.Children.Add(Text($"{b.RecordedDays:N0} of {report.Range.Days:N0} days with complete macros", 12, muted: true, margin: new(0, 8, 0, 0)));

            var card = Panel(body);
            if (grid.Children.Count < reports.Length - 1) card.Margin = new(0, 0, 10, 0);
            grid.Children.Add(card);
        }
        return grid;
    }

    internal static FrameworkElement Swatch(string label, string brushKey, PlotStyle style, PlotMarker marker = PlotMarker.Circle)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 1, 14, 1) };
        Shape mark;
        if (style == PlotStyle.Bar)
        {
            mark = new Rectangle { Width = 12, Height = 10, RadiusX = 2, RadiusY = 2 };
            mark.SetResourceReference(Shape.FillProperty, brushKey);
        }
        else if (style == PlotStyle.Points)
        {
            mark = marker is PlotMarker.Diamond or PlotMarker.Square
                ? new Rectangle { Width = 7, Height = 7 }
                : new Ellipse { Width = 7, Height = 7 };
            if (marker == PlotMarker.Diamond)
            {
                mark.RenderTransformOrigin = new Point(0.5, 0.5);
                mark.RenderTransform = new RotateTransform(45);
            }
            if (marker == PlotMarker.Hollow)
            {
                mark.StrokeThickness = 1.3;
                mark.SetResourceReference(Shape.StrokeProperty, brushKey);
            }
            else mark.SetResourceReference(Shape.FillProperty, brushKey);
        }
        else
        {
            mark = new Line { Width = 22, Height = 8, X1 = 0, X2 = 22, Y1 = 4, Y2 = 4, StrokeThickness = 2 };
            if (style == PlotStyle.Dashed) mark.StrokeDashArray = new([3, 2]);
            if (style == PlotStyle.Dotted) mark.StrokeDashArray = new([1, 2]);
            mark.SetResourceReference(Shape.StrokeProperty, brushKey);
        }
        mark.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(mark);
        panel.Children.Add(Text(label, 12, margin: new(6, 0, 0, 0)));
        return panel;
    }

    static DataGrid DataTable(ReportTable table, bool mealSummary)
    {
        var grid = new DataGrid
        {
            ItemsSource = table.Rows.Select(row => row.Select(DisplayValue).ToArray()).ToArray(),
            CanUserSortColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            SelectionUnit = DataGridSelectionUnit.Cell
        };
        AutomationProperties.SetName(grid, mealSummary ? "Meal totals" : "Daily values");
        for (int i = 0; i < table.Headers.Length; i++)
        {
            var column = new DataGridTextColumn { Header = table.Headers[i], Binding = new Binding($"[{i}]"),
                MinWidth = i == 0 ? 112 : 60, Width = new(1, DataGridLengthUnitType.SizeToHeader) };
            if (mealSummary)
            {
                string label = table.Headers[i] == "Saturated fat (g)" ? "Sat. fat (g)" : table.Headers[i];
                column.Header = new TextBlock { Text = label.Replace(" (", "\n("), FontSize = 12, ToolTip = table.Headers[i] };
                column.MinWidth = MealColumnWidths[i];
                column.Width = new(MealColumnWidths[i]);
            }
            grid.Columns.Add(column);
        }
        return grid;
    }

    static Grid PaperTable(ReportTable table)
    {
        var grid = new Grid();
        for (int i = 0; i < table.Headers.Length; i++)
            grid.ColumnDefinitions.Add(new() { Width = new(i == 0 ? 1.45 : i == 1 ? 0.6 : 1, GridUnitType.Star) });

        void AddRow(string[] cells, int row)
        {
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var strip = new Border { Padding = new(0, 3, 0, 3) };
            strip.SetResourceReference(Border.BackgroundProperty, row == 0 ? "HeadingBackground" : row % 2 == 0 ? "AlternateSurface" : "Surface");
            Grid.SetRow(strip, row);
            Grid.SetColumnSpan(strip, cells.Length);
            grid.Children.Add(strip);
            for (int i = 0; i < cells.Length; i++)
            {
                var cell = Text(cells[i], 12, bold: row <= 1, margin: new(5, 6, 5, 6));
                cell.TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right;
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, i);
                grid.Children.Add(cell);
            }
        }

        AddRow(table.Headers, 0);
        for (int i = 0; i < table.Rows.Length; i++) AddRow(table.Rows[i].Select(DisplayValue).ToArray(), i + 1);
        return grid;
    }

    static string DisplayValue(object? value) => value switch
    {
        null => "—", double number => ReportViews.Format(number), DateOnly date => date.ToString("d"),
        int number => number.ToString("N0"), long number => number.ToString("N0"), _ => value.ToString() ?? ""
    };

    static Border Panel(UIElement content)
    {
        var panel = new Border { Child = content };
        panel.SetResourceReference(FrameworkElement.StyleProperty, "Panel");
        return panel;
    }

    static TextBlock Text(string value, double size, bool bold = false, bool muted = false, Thickness margin = default)
    {
        var text = new TextBlock { Text = value, FontSize = size, Margin = margin, TextWrapping = TextWrapping.Wrap };
        if (bold) text.FontWeight = FontWeights.SemiBold;
        text.SetResourceReference(TextBlock.ForegroundProperty, muted ? "MutedText" : "Ink");
        return text;
    }
}
