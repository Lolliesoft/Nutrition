using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace NutritionDiary.Wpf;

internal sealed class ReportChart : FrameworkElement
{
    readonly ReportTrend? trend;
    readonly MacroReport? macro;
    readonly PlotSeries[] lines = [];
    readonly PlotSeries[] bars = [];
    readonly AxisScale axis;
    Rect plot;
    int? cursor;

    static readonly DependencyProperty AccentProperty = DependencyProperty.Register("Accent", typeof(Brush), typeof(ReportChart),
        new FrameworkPropertyMetadata(Brushes.Teal, FrameworkPropertyMetadataOptions.AffectsRender));

    public ReportChart(ReportTrend trend, bool interactive)
    {
        this.trend = trend;
        Height = 240;
        Focusable = interactive;
        IsHitTestVisible = interactive;
        ClipToBounds = true;
        SetResourceReference(AccentProperty, "Accent");
        AutomationProperties.SetName(this, $"Daily chart in {trend.Unit}");
        if (interactive) AutomationProperties.SetHelpText(this, "Use Left, Right, Home and End to read dates on the chart. Daily values are also available in the table.");

        lines = trend.Series.Where(series => series.Style is not (PlotStyle.Bar or PlotStyle.TableOnly)).ToArray();
        bars = trend.Series.Where(series => series.Style == PlotStyle.Bar).ToArray();
        var stackedExtents = bars.SelectMany(series => series.Points).GroupBy(point => point.Key)
            .SelectMany(day => new[] { day.Where(point => point.Value > 0).Sum(p => p.Value), day.Where(point => point.Value < 0).Sum(p => p.Value) });
        axis = AxisScale.For(lines.SelectMany(line => line.Level.HasValue ? [line.Level.Value] : line.Points.Values)
            .Concat(stackedExtents), trend.TightAxis);
    }

    public ReportChart(MacroReport macro)
    {
        this.macro = macro;
        Height = 162;
        SetResourceReference(AccentProperty, "Accent");
        AutomationProperties.SetName(this, macro.Title);
    }

    public event Action<int?>? CursorChanged;

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (macro != null) DrawMacro(drawing, macro);
        if (trend != null) DrawTrend(drawing, trend);
    }

    void DrawTrend(DrawingContext drawing, ReportTrend data)
    {
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        plot = new Rect(60, 20, Math.Max(1, ActualWidth - 78), Math.Max(1, ActualHeight - 52));
        var ink = BrushFor("Ink");
        var muted = BrushFor("MutedText");
        var grid = new Pen(BrushFor("BorderLine"), 1);
        Text(drawing, data.Unit, muted, 3, 0);

        int labelInterval = Math.Max(1, (int)Math.Ceiling(14 * axis.Ticks / plot.Height));
        for (int tick = 0; tick <= axis.Ticks; tick++)
        {
            double value = axis.Minimum + axis.Step * tick;
            double y = Project(value);
            drawing.DrawLine(grid, new(plot.Left, y), new(plot.Right, y));
            if (tick % labelInterval != 0) continue;
            string label = AxisLabel(value * axis.Factor, axis.Step * axis.Factor);
            var text = Label(label, muted);
            drawing.DrawText(text, new(plot.Left - text.Width - 7, y - text.Height / 2));
        }

        int count = Math.Min(data.Range.Days, Math.Clamp((int)(plot.Width / 105) + 1, 2, 7));
        for (int i = 0; i < count; i++)
        {
            int offset = count == 1 ? 0 : (int)Math.Round((data.Range.Days - 1d) * i / (count - 1));
            var date = data.Range.DateAt(offset);
            var label = Label(date.ToString(data.Range.Days > 180 ? "MMM yy" : "MMM d"), muted);
            drawing.DrawText(label, new(Math.Clamp(X(offset) - label.Width / 2, 0, Math.Max(0, ActualWidth - label.Width)), plot.Bottom + 8));
        }

        drawing.PushClip(new RectangleGeometry(plot));
        if (data.EventOffsets.Count > 0)
        {
            var annotation = new Pen(BrushFor("InfoText"), 1.8) { DashStyle = DashStyles.Dash };
            foreach (int offset in data.EventOffsets)
                drawing.DrawLine(annotation, new(X(offset), plot.Top), new(X(offset), plot.Bottom));
        }
        foreach (var line in lines.Where(series => series.Level.HasValue))
            drawing.DrawLine(PenFor(line), new(plot.Left, Y(line.Level!.Value)), new(plot.Right, Y(line.Level.Value)));

        DrawBars(drawing, data.Range.Days);
        foreach (var line in lines.Where(series => !series.Level.HasValue)) DrawLine(drawing, line, data.ConnectAcrossGaps);

        if (cursor is int day)
        {
            double x = X(day);
            var guide = new Pen(muted, 1) { DashStyle = DashStyles.Dot };
            drawing.DrawLine(guide, new(x, plot.Top), new(x, plot.Bottom));
            foreach (var line in lines.Where(series => !series.Level.HasValue))
                if (line.ValueAt(day) is double value) drawing.DrawEllipse(BrushFor(line.BrushKey), null, new(x, Y(value)), 4, 4);
        }
        drawing.Pop();

        if (!data.Series.Any(series => series.Points.Count != 0))
        {
            var message = Label("No values for this period", muted, 14);
            var center = new Point(plot.Left + (plot.Width - message.Width) / 2, plot.Top + (plot.Height - message.Height) / 2);
            drawing.DrawRoundedRectangle(BrushFor("Surface"), grid, new Rect(center.X - 12, center.Y - 7, message.Width + 24, message.Height + 14), 5, 5);
            drawing.DrawText(message, center);
        }

        if (IsKeyboardFocused) drawing.DrawRectangle(null, new Pen(ink, 1), new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1));
    }

    void DrawBars(DrawingContext drawing, int days)
    {
        double width = Math.Clamp(0.64 * plot.Width / days, 1, 60);
        var positive = new Dictionary<int, double>();
        var negative = new Dictionary<int, double>();
        foreach (var series in bars)
        {
            var brush = BrushFor(series.BrushKey);
            foreach (var point in series.Points)
            {
                var offsets = point.Value >= 0 ? positive : negative;
                double from = offsets.GetValueOrDefault(point.Key);
                double to = from + point.Value;
                offsets[point.Key] = to;
                if (!double.IsFinite(to)) continue;
                double top = Math.Min(Y(from), Y(to));
                double height = Math.Max(2, Math.Abs(Y(from) - Y(to)));
                drawing.DrawRectangle(brush, null, new Rect(X(point.Key) - width / 2, Math.Min(top, plot.Bottom - height), width, height));
            }
        }
    }

    void DrawLine(DrawingContext drawing, PlotSeries series, bool connectAcrossGaps)
    {
        var pen = PenFor(series);
        int? previous = null;
        Point previousPosition = default;
        double marker = series.Points.Count < 60 ? 2.8 : 1.5;
        foreach (var point in series.Points.OrderBy(p => p.Key))
        {
            Point position = new(X(point.Key), Y(point.Value));
            if (series.Style != PlotStyle.Points && previous.HasValue && (connectAcrossGaps || point.Key - previous == 1))
                drawing.DrawLine(pen, previousPosition, position);
            DrawPoint(drawing, pen.Brush, position, marker, series.Marker);
            previous = point.Key;
            previousPosition = position;
        }
    }

    private static void DrawPoint(DrawingContext drawing, Brush ink, Point position, double radius, PlotMarker marker)
    {
        if (marker == PlotMarker.Circle)
        {
            drawing.DrawEllipse(ink, null, position, radius, radius);
            return;
        }
        radius = Math.Max(3.3, radius);
        if (marker == PlotMarker.Hollow)
        {
            drawing.DrawEllipse(null, new Pen(ink, 1.3), position, radius, radius);
            return;
        }
        if (marker == PlotMarker.Diamond)
            drawing.PushTransform(new RotateTransform(45, position.X, position.Y));
        drawing.DrawRectangle(ink, null, new Rect(position.X - radius, position.Y - radius, 2 * radius, 2 * radius));
        if (marker == PlotMarker.Diamond) drawing.Pop();
    }

    void DrawMacro(DrawingContext drawing, MacroReport report)
    {
        var b = report.Breakdown;
        Point center = new(ActualWidth / 2, ActualHeight / 2);
        const double radius = 64, thickness = 19;
        drawing.DrawEllipse(null, new Pen(BrushFor("ProgressTrack"), thickness), center, radius, radius);

        if (double.IsFinite(b.Calories) && b.Calories > 0)
        {
            double start = -90;
            foreach (var (value, key) in new[] { (b.Carbs, "Accent"), (b.Protein, "InfoText"), (b.Fat, "WarningText") })
            {
                if (value <= 0) continue;
                double sweep = value / b.Calories * 360;
                var pen = new Pen(BrushFor(key), thickness);
                if (sweep >= 359.999) drawing.DrawEllipse(null, pen, center, radius, radius);
                else
                {
                    double gap = Math.Min(1.5, sweep / 4);
                    Point At(double degrees) => new(center.X + radius * Math.Cos(degrees * Math.PI / 180),
                        center.Y + radius * Math.Sin(degrees * Math.PI / 180));
                    var arc = new StreamGeometry();
                    using (var geometry = arc.Open())
                    {
                        geometry.BeginFigure(At(start + gap), false, false);
                        geometry.ArcTo(At(start + sweep - gap), new(radius, radius), 0, sweep - 2 * gap > 180, SweepDirection.Clockwise, true, false);
                    }
                    drawing.DrawGeometry(null, pen, arc);
                }
                start += sweep;
            }
        }

        string number = b.RecordedDays == 0 ? "—" : ReportViews.Format(b.Calories);
        var amount = Label(number, BrushFor("Ink"), 22, true);
        var caption = Label(report.Range.Days == 1 ? "macro Calories" : "avg. macro Calories", BrushFor("MutedText"), 11);
        drawing.DrawText(amount, new(center.X - amount.Width / 2, center.Y - amount.Height + 4));
        drawing.DrawText(caption, new(center.X - caption.Width / 2, center.Y + 6));
    }

    double X(int day) => plot.Left + plot.Width * (day + 0.5) / trend!.Range.Days;
    double Y(double value) => Project(value / axis.Factor);
    double Project(double scaled) => plot.Bottom - (scaled - axis.Minimum) / (axis.Step * axis.Ticks) * plot.Height;

    Brush BrushFor(string key) => (TryFindResource(key) as Brush) ?? Brushes.Black;
    Pen PenFor(PlotSeries series) => new(BrushFor(series.BrushKey), series.Level.HasValue ? 1.6 : 2.2)
    {
        DashStyle = series.Style switch { PlotStyle.Dashed => DashStyles.Dash, PlotStyle.Dotted => DashStyles.Dot, _ => DashStyles.Solid }
    };

    void Text(DrawingContext drawing, string text, Brush brush, double x, double y) => drawing.DrawText(Label(text, brush), new(x, y));

    FormattedText Label(string value, Brush brush, double size = 11, bool bold = false) => new(value, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
            bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    static string AxisLabel(double value, double step)
    {
        if (double.IsFinite(step) && Math.Abs(value) < step * 1e-6) return "0";
        if (Math.Abs(value) >= 1e9 || Math.Abs(step) < 0.001) return value.ToString("0.##E+0");
        if (Math.Abs(value) >= 1e6 && step >= 1e5) return $"{value / 1e6:0.##}M";
        if (Math.Abs(value) >= 1e3 && step >= 100) return $"{value / 1e3:0.##}k";
        return value.ToString("#,0.###");
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (trend == null || !plot.Contains(point)) { SetCursor(null); return; }
        SetCursor(Math.Clamp((int)((point.X - plot.Left) / plot.Width * trend.Range.Days), 0, trend.Range.Days - 1));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsKeyboardFocused) SetCursor(null);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        SetCursor(cursor ?? trend?.Range.Days - 1);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        SetCursor(null);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (trend == null) return;
        int last = trend.Range.Days - 1;
        int current = cursor ?? last;
        int? next = e.Key switch { Key.Left => Math.Max(0, current - 1), Key.Right => Math.Min(last, current + 1),
            Key.Home => 0, Key.End => last, _ => null };
        if (!next.HasValue) return;
        SetCursor(next);
        e.Handled = true;
    }

    void SetCursor(int? value)
    {
        if (cursor == value) return;
        cursor = value;
        CursorChanged?.Invoke(value);
        InvalidateVisual();
    }

    readonly record struct AxisScale(double Factor, double Minimum, double Step, int Ticks)
    {
        public static AxisScale For(IEnumerable<double> values, bool tight)
        {
            var numbers = values.Where(double.IsFinite).ToArray();
            if (numbers.Length == 0) return new(1, 0, 1, 4);
            double min = numbers.Min(), max = numbers.Max();
            double factor = Math.Max(1, Math.Max(Math.Abs(min), Math.Abs(max)));
            min /= factor;
            max /= factor;
            if (tight)
            {
                double padding = Math.Max((max - min) * 0.1, Math.Max(0.5 / factor, 0.000001));
                min -= padding;
                max += padding;
            }
            else
            {
                min = Math.Min(0, min);
                max = Math.Max(0, max);
            }
            if (max <= min) return new(1, 0, 1, 4);

            double rawStep = Math.Max((max - min) * factor / 4, 0.01);
            if (!double.IsFinite(rawStep)) rawStep = (max - min) / 4 * factor;
            double power = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
            double ratio = rawStep / power;
            double step = (ratio <= 1 ? 1 : ratio <= 2 ? 2 : ratio <= 5 ? 5 : 10) * (power / factor);
            double bottom = Math.Floor(min / step);
            double top = Math.Ceiling(max / step);
            return new(factor, bottom * step, step, Math.Max(1, (int)(top - bottom)));
        }
    }
}
