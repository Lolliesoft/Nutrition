namespace CalorieContext.Mobile;

// Decorative only. Access status, permission counts and Manage stay native and can wrap independently.
internal sealed class HealthWatchBanner : GraphicsView, IDrawable
{
    private static readonly BindableProperty SurfaceProperty = BindableProperty.Create(
        "Surface", typeof(Color), typeof(HealthWatchBanner), Colors.Transparent,
        propertyChanged: (view, _, _) => ((HealthWatchBanner)view).Invalidate());

    public HealthWatchBanner()
    {
        Drawable = this;
        SetDynamicResource(SurfaceProperty, "PageSurface");
    }

    private static Color Mix(Color a, Color b, float t) =>
        new(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t);

    private static readonly LinearGradientPaint Steel = new()
    {
        StartPoint = new(0, 0), EndPoint = new(.9, 1),
        GradientStops = [new(0, Colors.White), new(.23f, Color.FromArgb("#7598B3")),
            new(.46f, Color.FromArgb("#D7F2F5")), new(.62f, Color.FromArgb("#5C839A")),
            new(1, Color.FromArgb("#163853"))]
    };

    public void Draw(ICanvas canvas, RectF bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var app = Application.Current as App;
        var palette = app?.Palette ?? BrandPalette.Default;
        var (tile, ring, ink) = palette.GetColors();
        var band = palette.LightTile ? tile : ring;
        var deep = palette.LightTile ? ink : tile;
        var highlight = palette.Key switch
        {
            "ocean_blue" or "charcoal_gold" => Color.FromArgb("#DCFF79"),
            "cyber_yellow" => Color.FromArgb("#69F5EB"),
            _ => Color.FromArgb("#FFCF66")
        };
        var glow = app?.RequestedTheme == AppTheme.Dark ? .36f : .58f;
        // Use the same proportions in portrait and landscape. A tall status message can grow the strap.
        float scale = Math.Min(bounds.Width / 172, bounds.Height / 146);
        canvas.SaveState();
        canvas.Antialias = true;
        canvas.ClipRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        canvas.Translate(bounds.Center.X, bounds.Center.Y);
        canvas.Scale(scale, scale);
        canvas.SaveState();
        canvas.SetFillPaint(new RadialGradientPaint
        {
            GradientStops = [new(0, band.WithAlpha(glow)), new(1, band.WithAlpha(0))]
        }, new RectF(-104, -104, 208, 208));
        canvas.FillCircle(0, 0, 104);
        canvas.RestoreState();

        var signal = Mix(band, Colors.White, .22f);
        canvas.StrokeColor = signal.WithAlpha(.45f);
        canvas.StrokeDashPattern = [2, 6];
        canvas.StrokeSize = 3.4f;
        canvas.DrawCircle(0, 0, 63);
        canvas.StrokeDashPattern = null;
        canvas.StrokeColor = Colors.White.WithAlpha(.30f);
        canvas.StrokeSize = .75f;
        canvas.DrawCircle(0, 0, 75);
        canvas.StrokeColor = signal;
        canvas.StrokeSize = 2.65f;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(PathBuilder.Build("M-91 2 H-82 L-77 -9 L-70 18 L-63 -24 L-55 2 H57 L65 -10 L72 7 L78 -1 H96"));
        Glint(47, -43, 1);
        Glint(55, -51, .48f);
        Glint(-58, 33, .85f);

        canvas.Rotate(18);
        float reach = Math.Max(105, bounds.Height / scale * .55f + 14);
        var strap = new PathF();
        strap.MoveTo(-25, -reach);
        strap.LineTo(25, -reach);
        strap.LineTo(29, 0);
        strap.LineTo(23, reach);
        strap.LineTo(-24, reach);
        strap.LineTo(-30, 0);
        strap.Close();
        canvas.SaveState();
        canvas.SetFillPaint(new LinearGradientPaint
        {
            StartPoint = new(0, 0), EndPoint = new(.35, 1),
            GradientStops = [new(0, Mix(band, Colors.White, .75f)), new(.34f, band), new(1, Mix(band, deep, .52f))]
        }, new RectF(-30, -reach, 59, reach * 2));
        canvas.FillPath(strap);
        canvas.RestoreState();
        canvas.StrokeColor = deep.WithAlpha(.45f);
        canvas.StrokeSize = 3.5f;
        canvas.DrawLine(-12, -reach, -12, reach);
        canvas.DrawLine(12, -reach, 12, reach);
        canvas.FillColor = deep;
        for (float y = 48; y <= reach; y += 12) canvas.FillCircle(0, y, 3);

        canvas.FillColor = Color.FromArgb("#091C36");
        canvas.FillRoundedRectangle(-40, -43, 82, 90, 25);
        canvas.SaveState();
        canvas.SetFillPaint(Steel, new RectF(39, -17, 8, 18));
        canvas.FillRoundedRectangle(39, -17, 8, 18, 3);
        canvas.SetFillPaint(Steel, new RectF(-42, -46, 82, 90));
        canvas.FillRoundedRectangle(-42, -46, 82, 90, 25);
        canvas.RestoreState();
        canvas.FillColor = Color.FromArgb("#0B162B");
        canvas.FillRoundedRectangle(-38.5f, -42.5f, 75, 83, 22);
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeSize = 6.7f;
        // Static decorative rings, independent of any reading or permission.
        Ring(29, 296, Color.FromArgb("#FF6366"));
        Ring(20.6f, 245, highlight);
        Ring(12.2f, 216, band);
        canvas.FillColor = Colors.White;
        canvas.FillPath(PathBuilder.Build("M-2 4 L-6 -1 Q-7 -6 -2 -4 Q3 -6 3 -1 Z"));
        canvas.FillColor = Colors.White.WithAlpha(.08f);
        canvas.FillPath(PathBuilder.Build("M-36 -17 Q-38 -40 -15 -40 L9 -40 L-36 21 Z"));
        canvas.RestoreState();

        void Ring(float radius, float sweep, Color color)
        {
            canvas.StrokeColor = color.WithAlpha(.25f);
            canvas.DrawCircle(-1, -1, radius);
            canvas.StrokeColor = color;
            canvas.DrawArc(-1 - radius, -1 - radius, radius * 2, radius * 2,
                90, 90 - sweep, clockwise: true, closed: false);
        }

        void Glint(float x, float y, float size)
        {
            canvas.SaveState();
            canvas.Translate(x, y);
            canvas.Scale(size, size);
            canvas.FillColor = Colors.White;
            canvas.FillPath(PathBuilder.Build("M0 -7 Q1 -1 6 0 Q1 1 0 7 Q-1 1 -6 0 Q-1 -1 0 -7 Z"));
            canvas.RestoreState();
        }
    }
}
