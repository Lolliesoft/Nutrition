using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class TargetPlannerWindow
{
    internal HealthProfile AdvisorProfile { get; init; } = new();

    private void Correct(long id, string name) => Run(() =>
    {
        double offset = MonthlyScroll.VerticalOffset;
        new NutrientCorrectionWindow(this, database, id, name).ShowDialog();
        monthly = null;
        RefreshReport();
        MonthlyScroll.ScrollToVerticalOffset(offset);
    });

    private void ShowInsights(NutritionDate[] dates, NutritionField field)
    {
        if (reportMode == 6)
        {
            if (!dates.Any(x => x.Logged != null)) { Note("No foods logged in this period."); return; }
            Note("Complete days as a share of days with food. Select a missing count to review those portions.");
            foreach (var row in NutrientInsights.CoverageFor(dates))
            {
                var grid = AddMeter(row.Field.Name, $"{row.Complete} of {row.Logged} days", row.Percent!.Value / 100);
                if (row.MissingEntries == 0) continue;
                var button = Link($"{row.MissingEntries} missing", "Review portions missing " + row.Field.Name);
                button.Click += (_, _) => Run(() =>
                {
                    gapName = row.Field.Name;
                    reportMode = 5;
                    RenderReport();
                });
                Grid.SetColumn(button, 4);
                grid.Children.Add(button);
            }
            return;
        }
        var info = NutrientInsights.For(dates, field);
        if (reportMode == 7)
        {
            Note(info.ContributionNote);
            int shown = 0;
            void More()
            {
                foreach (var food in info.Contributors.Skip(shown).Take(25))
                {
                    AddMeter(food.Name, $"{food.Amount:N2} {field.Unit}", food.Share,
                        food.Count == 1 ? "1 portion" : $"{food.Count} portions");
                    shown++;
                }
                if (shown == info.Contributors.Length) return;
                var more = Link("Show more foods", "Show the next foods");
                more.Click += (_, _) => { MonthlyTables.Children.Remove(more); More(); };
                MonthlyTables.Children.Add(more);
            }
            More();
            return;
        }
        Note(info.Coverage.Description + (info.Readings.Length == 0 ?
            ". No complete days to plot. Check Missing data or choose another period." :
            ". Drag or use the arrows to review complete days."));
        var limit = NutrientInsights.AdvisorLimit(AdvisorProfile, field.Name);
        if (info.Readings.Length > 0)
            AddChart(info, dates[0].Date, dates[^1].Date, limit);
        if (info.LimitSummary(limit) is string summary)
            Note("Health Advisor · " + summary);
    }

    private Grid AddMeter(string title, string detail, double fraction, string? end = null, bool empty = false)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 5), MinHeight = 40 };
        foreach (int width in new[] { 30, 23, 12, 17, 18 })
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(width, GridUnitType.Star) });
        void Add(int column, FrameworkElement child)
        {
            child.VerticalAlignment = VerticalAlignment.Center;
            child.Margin = new Thickness(4);
            Grid.SetColumn(child, column);
            grid.Children.Add(child);
        }
        Add(0, new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
        var bar = new ProgressBar { Maximum = 1, Value = Math.Clamp(fraction, 0, 1), Height = 8, BorderThickness = new Thickness(0) };
        bar.SetResourceReference(ProgressBar.ForegroundProperty, "Accent");
        AutomationProperties.SetName(bar, title);
        Add(1, bar);
        Add(2, new TextBlock { Text = empty ? "—" : $"{fraction * 100:0.#}%", TextAlignment = TextAlignment.Right });
        Add(3, new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right });
        if (end != null) Add(4, new TextBlock { Text = end, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var panel = new Border { Child = grid, Padding = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(6) };
        panel.SetResourceReference(Border.BackgroundProperty, "AlternateSurface");
        MonthlyTables.Children.Add(panel);
        return grid;
    }

    private void AddChart(NutrientInsights info, DateOnly first, DateOnly last, double? limit)
    {
        var readings = info.Readings;
        double peak = readings.Max(p => p.Amount);
        bool reference = limit is > 0 && double.IsFinite(limit.Value);
        if (reference) peak = Math.Max(peak, limit!.Value);
        if (peak == 0) peak = 1;
        int index = readings.Length - 1;
        var strip = new DockPanel();
        var previous = Link("‹", "Previous complete day");
        var next = Link("›", "Next complete day");
        previous.MinWidth = next.MinWidth = 44;
        previous.FontSize = next.FontSize = 18;
        DockPanel.SetDock(next, Dock.Right);
        strip.Children.Add(previous);
        strip.Children.Add(next);
        var caption = new TextBlock { FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        strip.Children.Add(caption);
        MonthlyTables.Children.Add(strip);
        var chart = new Canvas { Height = 145, Background = Brushes.Transparent, Cursor = Cursors.Hand, ClipToBounds = true };
        var plot = new Grid();
        plot.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        plot.ColumnDefinitions.Add(new());
        var scale = new Grid { Height = chart.Height, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var (amount, align) in new[] { (peak, VerticalAlignment.Top), (peak / 2, VerticalAlignment.Center), (0d, VerticalAlignment.Bottom) })
        {
            var tick = new TextBlock { Text = amount.ToString("0.##"), FontSize = 12,
                VerticalAlignment = align, HorizontalAlignment = HorizontalAlignment.Right };
            tick.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
            scale.Children.Add(tick);
        }
        plot.Children.Add(scale);
        Grid.SetColumn(chart, 1);
        plot.Children.Add(chart);
        MonthlyTables.Children.Add(plot);
        var labels = new DockPanel();
        labels.Children.Add(new TextBlock { Text = first.ToString("MMM d, yyyy") });
        labels.Children.Add(new TextBlock { Text = last.ToString("MMM d, yyyy"), TextAlignment = TextAlignment.Right });
        MonthlyTables.Children.Add(labels);
        var bars = readings.Select(_ => new Rectangle { RadiusX = 2, RadiusY = 2 }).ToArray();
        foreach (var bar in bars)
        {
            bar.SetResourceReference(Shape.FillProperty, "Accent");
            chart.Children.Add(bar);
        }
        var baseline = new Line { StrokeThickness = 1, Opacity = .4 };
        baseline.SetResourceReference(Shape.StrokeProperty, "MutedText");
        chart.Children.Add(baseline);
        var rule = new Line { StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 },
            ToolTip = "Current daily limit" };
        rule.SetResourceReference(Shape.StrokeProperty, "Ink");
        if (reference) chart.Children.Add(rule);
        int span = last.DayNumber - first.DayNumber + 1;
        double X(NutrientReading item) => chart.ActualWidth * (item.Day.DayNumber - first.DayNumber + .5) / span;
        void Select(int i)
        {
            bars[index].Opacity = .4;
            index = Math.Clamp(i, 0, readings.Length - 1);
            bars[index].Opacity = 1;
            var item = readings[index];
            caption.Text = $"{item.Day:ddd, MMM d, yyyy}    ·    {item.Amount:N2} {info.Field.Unit}";
            previous.IsEnabled = index > 0;
            next.IsEnabled = index + 1 < readings.Length;
        }
        chart.SizeChanged += (_, _) =>
        {
            baseline.X2 = rule.X2 = chart.ActualWidth;
            baseline.Y1 = baseline.Y2 = chart.Height - 7;
            if (reference) rule.Y1 = rule.Y2 = chart.Height - 7 - limit!.Value / peak * (chart.Height - 14);
            for (int i = 0; i < readings.Length; i++)
            {
                var bar = bars[i];
                bar.Width = Math.Clamp(chart.ActualWidth / span * .68, 1, 44);
                bar.Height = Math.Max(2, readings[i].Amount / peak * (chart.Height - 14));
                Canvas.SetLeft(bar, X(readings[i]) - bar.Width / 2);
                Canvas.SetBottom(bar, 7);
                bar.Opacity = i == index ? 1 : .4;
            }
        };
        void Pick(double x) => Select(Enumerable.Range(0, readings.Length).MinBy(i => Math.Abs(X(readings[i]) - x)));
        chart.MouseLeftButtonDown += (_, e) => { chart.CaptureMouse(); Pick(e.GetPosition(chart).X); };
        chart.MouseMove += (_, e) => { if (chart.IsMouseCaptured) Pick(e.GetPosition(chart).X); };
        chart.MouseLeftButtonUp += (_, _) => chart.ReleaseMouseCapture();
        previous.Click += (_, _) => Select(index - 1);
        next.Click += (_, _) => Select(index + 1);
        Select(index);
    }
}
