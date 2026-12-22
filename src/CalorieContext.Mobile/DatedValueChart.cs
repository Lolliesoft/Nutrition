using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed class DatedValueChart(bool connect = false, bool bridgeGaps = true) : IDrawable
{
    private DateOnly first;
    private DateOnly last;
    private IReadOnlyList<DatedReading> readings = [];
    private IReadOnlyList<DateOnly> markerDates = [];
    private RectF plot;
    internal WeightComparison? Selection { get; set; }

    internal int NearestReading(double x) => plot.Width <= 0 ? -1 :
        WeightComparison.Nearest(readings, first.DayNumber + (x - plot.Left) / plot.Width * (last.DayNumber - first.DayNumber));

    internal void Show(DateOnly from, DateOnly through, IReadOnlyList<DatedReading> values, IReadOnlyList<DateOnly>? markers = null)
    {
        first = from;
        last = through;
        readings = values;
        markerDates = markers ?? [];
        Selection = null;
        plot = default;
    }

    internal DateOnly? FindMarker(Point position)
    {
        if (plot.Width == 0 || position.Y < plot.Top - 10 || position.Y > plot.Bottom + 5)
            return null;
        const double touchRadius = 16;
        double distance = touchRadius;
        DateOnly? nearest = null;
        foreach (var date in markerDates)
        {
            double difference = Math.Abs(position.X - PositionForDate(date));
            if (difference <= distance)
            {
                nearest = date;
                distance = difference;
            }
        }
        return nearest;
    }

    public void Draw(ICanvas canvas, RectF bounds)
    {
        if (readings.Count == 0 || bounds.Width < 100 || bounds.Height < 70)
        {
            plot = default;
            return;
        }

        var app = Application.Current;
        bool dark = app?.RequestedTheme == AppTheme.Dark;
        var palette = app?.Resources;
        var ink = palette?[dark ? "Paper" : "Ink"] as Color ?? Colors.Black;
        var guide = palette?["Divider"] as Color ?? Colors.LightGray;
        var accent = palette?["Accent"] as Color ?? Colors.DarkSlateBlue;
        double min = readings.Min(reading => reading.Value);
        double max = readings.Max(reading => reading.Value);
        double midpoint = min / 2 + max / 2;
        string[] labels = [FormatAxis(max), FormatAxis(midpoint), FormatAxis(min)];
        float labelWidth = Math.Min(bounds.Width * 0.36f, 6 + labels.Max(label =>
            canvas.GetStringSize(label, Microsoft.Maui.Graphics.Font.Default, 11).Width));
        float left = bounds.Left + labelWidth + 7;
        float right = bounds.Right - (Selection.HasValue ? 12 : 7);
        float top = bounds.Top + (Selection.HasValue ? 12 : 10);
        float bottom = bounds.Bottom - 27;
        float plotHeight = bottom - top;
        plot = new RectF(left, top, right - left, plotHeight);

        canvas.Antialias = true;
        if (Selection is { } range)
        {
            float start = PositionForDate(range.From.Day), end = PositionForDate(range.To.Day);
            canvas.SaveState();
            canvas.FillColor = accent.WithAlpha(0.08f);
            canvas.FillRectangle(start, top, end - start, plotHeight);
            canvas.StrokeColor = accent.WithAlpha(0.65f);
            canvas.StrokeSize = 1;
            canvas.StrokeDashPattern = [3, 3];
            canvas.DrawLine(start, top, start, bottom + 4);
            if (!range.Single) canvas.DrawLine(end, top, end, bottom + 4);
            canvas.RestoreState();
        }
        canvas.StrokeColor = guide;
        canvas.StrokeSize = 1;
        canvas.FontColor = ink;
        canvas.FontSize = 11;
        for (int index = 0; index < labels.Length; index++)
        {
            float y = top + index * plotHeight / 2;
            canvas.DrawLine(left, y, right, y);
            if (min != max || index == 1)
                canvas.DrawString(labels[index], bounds.Left, y - 8, labelWidth, 16,
                    HorizontalAlignment.Right, VerticalAlignment.Center, TextFlow.ClipBounds);
        }

        string dateFormat = first.Year == last.Year ? "MMM d" : "MMM d, yyyy";
        if (first == last)
        {
            DrawDate(first, left, right - left, HorizontalAlignment.Center);
        }
        else
        {
            float halfWidth = (right - left) / 2;
            DrawDate(first, left, halfWidth, HorizontalAlignment.Left);
            DrawDate(last, left + halfWidth, halfWidth, HorizontalAlignment.Right);
        }

        if (markerDates.Count > 0)
            DrawMarkers(canvas, palette?["HealthInfo"] as Color ?? accent);

        canvas.StrokeColor = accent;
        canvas.FillColor = accent;
        canvas.StrokeSize = 2;
        PointF? previous = null;
        int previousDay = -1;
        double magnitude = Math.Max(Math.Abs(min), Math.Abs(max));
        foreach (var reading in readings)
        {
            float x = PositionForDate(reading.Day);
            double fraction = max == min ? 0.5 : double.IsFinite(max - min)
                ? (reading.Value - min) / (max - min)
                : (reading.Value / magnitude - min / magnitude) / (max / magnitude - min / magnitude);
            float y = bottom - (float)fraction * plotHeight;
            if (connect && previous is PointF point && (bridgeGaps || reading.Day.DayNumber == previousDay + 1))
                canvas.DrawLine(point.X, point.Y, x, y);
            if (Selection is { } selected && (reading.Day == selected.From.Day || reading.Day == selected.To.Day))
            {
                canvas.FillColor = accent.WithAlpha(.2f);
                canvas.FillCircle(x, y, 11);
                canvas.FillColor = accent;
                canvas.FillCircle(x, y, 5.5f);
            }
            else canvas.FillCircle(x, y, 3.75f);
            previous = new PointF(x, y);
            previousDay = reading.Day.DayNumber;
        }

        void DrawDate(DateOnly date, float x, float width, HorizontalAlignment alignment) =>
            canvas.DrawString(date.ToString(dateFormat, CultureInfo.CurrentCulture), x, bottom + 7, width, 18,
                alignment, VerticalAlignment.Center, TextFlow.ClipBounds);
    }

    private void DrawMarkers(ICanvas canvas, Color color)
    {
        canvas.SaveState();
        canvas.StrokeColor = canvas.FillColor = color;
        canvas.StrokeSize = 1.5f;
        canvas.StrokeDashPattern = [3, 3];
        foreach (var date in markerDates)
        {
            float x = PositionForDate(date);
            canvas.DrawLine(x, plot.Top, x, plot.Bottom);
            canvas.FillCircle(x, plot.Top - 4, 3);
        }
        canvas.RestoreState();
    }

    private float PositionForDate(DateOnly day)
    {
        int span = last.DayNumber - first.DayNumber;
        return span == 0 ? plot.Left + plot.Width / 2
            : plot.Left + plot.Width * (day.DayNumber - first.DayNumber) / span;
    }

    internal Func<double, string>? CustomAxis { get; set; }
    private string FormatAxis(double amount) => CustomAxis?.Invoke(amount) ?? amount.ToString(Math.Abs(amount) is >= 100000 or (> 0 and < 0.01)
        ? "0.##E+0" : "0.##", CultureInfo.CurrentCulture);
}
