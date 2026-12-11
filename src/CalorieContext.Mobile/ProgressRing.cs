namespace CalorieContext.Mobile;

internal sealed class ProgressRing : IDrawable
{
    private static readonly Color Track = Color.FromArgb("#608A8690");
    private static readonly Color Fill = Color.FromArgb("#668971");
    private static readonly Color Over = Color.FromArgb("#BC7451");

    internal double Fraction { get; set; }
    internal bool OverTarget { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        const float stroke = 8;
        float diameter = Math.Min(dirtyRect.Width, dirtyRect.Height) - stroke - 2;
        if (diameter <= 0)
            return;

        float x = dirtyRect.Center.X;
        float y = dirtyRect.Center.Y;
        float radius = diameter / 2;
        canvas.Antialias = true;
        canvas.StrokeSize = stroke;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = Track;
        canvas.DrawCircle(x, y, radius);

        canvas.StrokeColor = OverTarget ? Over : Fill;
        if (Fraction >= 1)
            canvas.DrawCircle(x, y, radius);
        else if (Fraction > 0)
            canvas.DrawArc(x - radius, y - radius, diameter, diameter, 90, 90 - (float)(360 * Fraction),
                clockwise: true, closed: false);
    }
}
