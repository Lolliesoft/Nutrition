namespace CalorieContext.Mobile;

// One uniform transform shared by the illustration and the real Android logo.
// Align to the bottom right so larger text can grow the sky without scaling the bowl.
internal sealed class PremiumBowl : GraphicsView, IDrawable
{
    private const float WidthUnits = 398, HeightUnits = 138;
    private const float CenterX = 309, CenterY = 71, BowlScale = 1.07f;
    private const float LogoY = 98.8f, LogoSize = 32;
    private static readonly BindableProperty SurfaceProperty = BindableProperty.Create(
        "Surface", typeof(Color), typeof(PremiumBowl), Colors.Transparent,
        propertyChanged: (view, _, _) => ((PremiumBowl)view).Invalidate());

    private PremiumBowl()
    {
        Drawable = this;
        InputTransparent = true;
        // PageSurface changes with both palette and light/dark appearance.
        SetDynamicResource(SurfaceProperty, "PageSurface");
        AutomationProperties.SetIsInAccessibleTree(this, false);
    }

    internal static Grid Create()
    {
        var art = new PremiumBowl();
        var logo = new Image
        {
            Aspect = Aspect.AspectFit, InputTransparent = true, IsVisible = false,
            HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.End
        };
        logo.SetDynamicResource(Image.SourceProperty, "ToolbarLogo");
        AutomationProperties.SetIsInAccessibleTree(logo, false);
        art.SizeChanged += (_, _) =>
        {
            double s = Math.Min(art.Width / WidthUnits, art.Height / HeightUnits);
            if (s <= 0) return;
            double side = s * LogoSize * BowlScale;
            logo.WidthRequest = logo.HeightRequest = side;
            logo.Margin = new Thickness(0, 0, (WidthUnits - CenterX) * s - side / 2,
                (HeightUnits - CenterY - (LogoY - CenterY) * BowlScale) * s - side / 2);
            logo.IsVisible = true;
        };
        return new Grid { InputTransparent = true, Children = { art, logo } };
    }

    private static Color Mix(Color a, Color b, float t) =>
        new(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t);

    private static LinearGradientPaint Gradient(Point start, Point end, params (float At, Color Color)[] stops) => new()
    {
        StartPoint = start, EndPoint = end,
        GradientStops = stops.Select(s => new PaintGradientStop(s.At, s.Color)).ToArray()
    };

    private static readonly LinearGradientPaint Leaf = Gradient(new(0, 0), new(.7, .8),
        (0, Hex("#D3EF73")), (1, Hex("#61BD65")));
    private static readonly LinearGradientPaint Tomato = Gradient(new(0, 0), new(.65, 1),
        (0, Hex("#FFAE6E")), (.4f, Hex("#FA6A54")), (1, Hex("#DE3452")));

    private static Color Hex(string hex) => Color.FromArgb(hex);

    public void Draw(ICanvas canvas, RectF bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var app = Application.Current as App;
        var palette = app?.Palette ?? BrandPalette.Default;
        var (glaze, ring, primary) = palette.GetColors();
        bool ocean = palette.Key == "ocean_blue";
        bool dark = app?.RequestedTheme == AppTheme.Dark;
        // The two pale tiles use the dark logo ink for the sky. Keep the glaze
        // true to the tile in both modes so the square behind the logo disappears.
        var deep = palette.LightTile ? primary : glaze;
        var light = palette.LightTile ? glaze : ring;
        var left = ocean ? Hex("#0A3E59") : Mix(deep, Colors.Black, .25f);
        var right = ocean ? Hex("#117893") : Mix(deep, light, .27f);
        if (dark)
        {
            left = Mix(left, Colors.Black, .35f);
            right = Mix(right, Colors.Black, .3f);
        }
        var sky = Gradient(new(0, 0), new(1, .4), (0, left), (1, right));
        var bowl = Gradient(new(0, 0), new(1, 0),
            (0, ocean ? Hex("#0A344C") : Mix(glaze, Colors.Black, .28f)),
            (.1f, ocean ? Hex("#155B76") : Mix(glaze, Colors.White, .12f)),
            (.22f, glaze), (.78f, glaze),
            (1, ocean ? Hex("#072F47") : Mix(glaze, Colors.Black, .36f)));
        canvas.SaveState();
        canvas.Antialias = true;
        canvas.SaveState();
        canvas.SetFillPaint(sky, bounds);
        canvas.FillRectangle(bounds);
        canvas.RestoreState();

        float scale = Math.Min(bounds.Width / WidthUnits, bounds.Height / HeightUnits);
        canvas.Translate(bounds.Right - WidthUnits * scale, bounds.Bottom - HeightUnits * scale);
        canvas.Scale(scale, scale);
        var halo = ocean ? Hex("#B1FFF9") : Mix(light, Colors.White, .36f);
        canvas.FillColor = halo.WithAlpha(.07f);
        canvas.FillCircle(308, 76, 68);
        canvas.FillColor = halo.WithAlpha(.09f);
        canvas.FillCircle(308, 76, 55);
        Fill((ocean && !dark ? Hex("#20849C") : Mix(right, light, .12f)).WithAlpha(.8f),
            "M-300 127 H-100 C43 121 73 110 147 118 C221 126 287 134 406 86 V148 H-300 Z");
        Fill(ocean && !dark ? Hex("#0C526E") : Mix(left, right, .37f),
            "M-300 129 H-100 Q44 100 179 125 Q314 150 398 107 V148 H-300 Z");
        Stroke(ocean ? Hex("#72D4C9") : light, 2.8f, "M-300 126 H-30 Q61 104 182 127 Q303 150 399 105");

        canvas.Translate(CenterX, CenterY);
        canvas.Scale(BowlScale, BowlScale);
        canvas.Translate(-CenterX, -CenterY);
        canvas.StrokeLineCap = LineCap.Round;
        canvas.FillColor = (ocean ? Hex("#003849") : left).WithAlpha(.35f);
        canvas.FillEllipse(264, 113, 94, 10);
        Star(238, 56, .7f);
        Star(271, 21, .86f);
        Star(374, 55, 1);

        canvas.SaveState();
        canvas.Rotate(34, 351, 44);
        canvas.FillColor = Hex("#FFCF83");
        canvas.FillRoundedRectangle(348.5f, 36, 5, 52, 2.5f);
        Fill(Hex("#FFCF83"), "M344 15 H346.5 V29 H349.8 V15 H352.2 V29 H355.5 V15 H358 V32 C358 41.33 344 41.33 344 32 Z");
        canvas.FillColor = Hex("#FFF1BE");
        canvas.FillRoundedRectangle(349.4f, 39, 1.6f, 32, .8f);
        canvas.RestoreState();

        canvas.FillColor = ocean ? Hex("#C5F4EC") : Mix(ring, Colors.White, .65f);
        canvas.FillEllipse(250, 61, 118, 28);
        canvas.FillColor = Hex("#1F775B");
        canvas.FillEllipse(254, 64, 110, 24);
        Fill(Hex("#6FC761"), "M268 78 Q243 71 251 61 Q243 47 255 47 Q258 37 266 43 Q278 34 282 50 Q295 53 284 67 L285 77 Z");
        Stroke(Hex("#30915D"), 1.6f, "M276 73 Q268 57 255 49 M269 62 L269 50 M264 57 L254 57");

        canvas.SaveState();
        canvas.Rotate(-24, 293, 50);
        Fill(Hex("#12694B"), "M270 70 Q271 22 293 22 Q312 22 316 70 Z");
        Fill(Hex("#B2DA4E"), "M274 70 Q275 26 293 26 Q310 26 313 70 Z");
        Fill(Hex("#F5ED94"), "M278 67 Q280 31 293 31 Q305 31 309 67 Z");
        canvas.FillColor = Hex("#B15A39");
        canvas.FillCircle(293, 56, 11);
        Stroke(Hex("#ED9B58"), 2.5f, "M286 54 Q288 48 293 49");
        canvas.RestoreState();

        Sprig(315, 53, 14, 1.3f);
        Sprig(314, 50, 76, 1.28f);
        Fill(Hex("#31A66C"), "M304 74 Q300 48 321 43 Q328 36 335 44 Q344 39 346 50 L353 73 Z");
        canvas.SaveState();
        canvas.Rotate(28, 335, 61);
        canvas.FillColor = Hex("#FFFDF1");
        canvas.FillEllipse(318, 39, 34, 44);
        canvas.FillColor = Hex("#FFB535");
        canvas.FillCircle(335, 64, 11);
        Stroke(Hex("#FFDF72"), 2.2f, "M328 60 Q331 55 336 56");
        canvas.RestoreState();
        Fill(Hex("#A3D862"), "M340 77 Q338 62 349 62 Q355 47 364 57 Q374 63 364 73 L357 78 Z");
        Stroke(Hex("#599D4C"), 1.6f, "M345 77 L362 60");

        canvas.SaveState();
        canvas.SetFillPaint(Tomato, new RectF(254.5f, 54.5f, 27, 27));
        canvas.FillCircle(268, 68, 13.5f);
        canvas.RestoreState();
        Stroke(Hex("#FFC590"), 2.4f, "M259 65 Q260 60 264 60");
        canvas.SaveState();
        canvas.Translate(289, 72);
        canvas.Rotate(-28);
        canvas.FillColor = Hex("#FF6646");
        canvas.FillCircle(0, 0, 12);
        canvas.FillColor = Hex("#FFB06B");
        canvas.FillCircle(0, 0, 9.6f);
        Fill(Hex("#E94232"), "M0 -8 Q5 -8 7 -4 L1 0 Z M-7 4 Q-8 -4 -2 -7 L-1 0 Z M1 8 Q7 7 8 -1 L1 2 Z");
        canvas.RestoreState();
        Fill(Hex("#8BC84D"), "M297 79 Q287 71 300 66 Q298 53 310 58 Q319 46 323 58 Q334 57 329 71 L338 80 Z");
        Stroke(Hex("#4C9B49"), 2, "M310 78 Q312 64 319 56 M313 67 L306 63 M312 73 L323 66");
        canvas.FillColor = Hex("#F05B41");
        canvas.FillCircle(337, 75, 9);

        canvas.SaveState();
        canvas.SetFillPaint(bowl, new RectF(251, 72, 116, 46));
        canvas.FillPath(PathBuilder.Build("M251 72 Q256 105 293 115 V118 H325 V115 Q361 106 367 72 Q310 81 251 72 Z"));
        canvas.RestoreState();
        Stroke(ring, 2, "M253 78 Q310 86 365 78");
        Stroke(Hex("#FFFDF2"), 5, "M251 72 Q310 81 367 72");
        var trim = ocean ? Hex("#84E3D9") : Mix(ring, Colors.White, .12f);
        Stroke(trim, 1.35f, "M294 115 H324");
        Stroke(trim.WithAlpha(.5f), 1.35f, "M258 85 Q266 101 284 107");
        Stroke(trim.WithAlpha(.26f), 1.35f, "M360 85 Q352 101 334 107");
        canvas.RestoreState();

        void Fill(Color color, string path)
        {
            canvas.FillColor = color;
            canvas.FillPath(PathBuilder.Build(path));
        }

        void Stroke(Color color, float width, string path)
        {
            canvas.StrokeColor = color;
            canvas.StrokeSize = width;
            canvas.DrawPath(PathBuilder.Build(path));
        }

        void Star(float x, float y, float size)
        {
            canvas.SaveState();
            canvas.Translate(x, y);
            canvas.Scale(size, size);
            Fill(Hex("#FFF6BE"), "M0 -7 Q1 -1 6 0 Q1 1 0 7 Q-1 1 -6 0 Q-1 -1 0 -7 Z");
            canvas.RestoreState();
        }

        void Sprig(float x, float y, float angle, float size)
        {
            canvas.SaveState();
            canvas.Translate(x, y);
            canvas.Rotate(angle);
            canvas.Scale(size, size);
            canvas.SaveState();
            canvas.SetFillPaint(Leaf, new RectF(-14, -26, 16, 26));
            canvas.FillPath(PathBuilder.Build("M0 0 Q-20 -7 -11 -26 Q5 -19 0 0 Z"));
            canvas.RestoreState();
            Stroke(Hex("#298858"), 1.4f, "M1 4 Q-4 -10 -9 -19");
            canvas.RestoreState();
        }
    }
}

internal enum PremiumMark { Check, Lock, Export, Import, Desktop }

internal sealed class PremiumIcon : GraphicsView, IDrawable
{
    private static readonly BindableProperty TintProperty = BindableProperty.Create(
        "Tint", typeof(Color), typeof(PremiumIcon), Colors.Transparent, propertyChanged: (view, _, _) => ((PremiumIcon)view).Invalidate());
    private readonly PremiumMark mark;

    internal PremiumIcon(PremiumMark mark, int size = 21)
    {
        this.mark = mark;
        WidthRequest = HeightRequest = size;
        VerticalOptions = LayoutOptions.Center;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Drawable = this;
        SetDynamicResource(TintProperty, mark == PremiumMark.Check ? "MealProteinText" : "Accent");
    }

    public void Draw(ICanvas canvas, RectF bounds)
    {
        float scale = Math.Min(bounds.Width, bounds.Height) / 24;
        if (scale <= 0) return;
        canvas.SaveState();
        canvas.Translate(bounds.Center.X - 12 * scale, bounds.Center.Y - 12 * scale);
        canvas.Scale(scale, scale);
        canvas.Antialias = true;
        canvas.StrokeColor = (Color)GetValue(TintProperty);
        canvas.StrokeSize = 2;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        switch (mark)
        {
            case PremiumMark.Lock:
                canvas.DrawRoundedRectangle(5, 10, 14, 11, 2);
                canvas.DrawPath(new PathF().MoveTo(8, 10).LineTo(8, 7).CurveTo(8, 1.6f, 16, 1.6f, 16, 7).LineTo(16, 10));
                canvas.DrawLine(12, 14, 12, 17);
                break;
            case PremiumMark.Check:
                canvas.DrawPath(new PathF().MoveTo(4, 12).LineTo(10, 18).LineTo(20, 6));
                break;
            case PremiumMark.Desktop:
                canvas.DrawRoundedRectangle(2, 4, 20, 13, 2);
                canvas.DrawLine(12, 17, 12, 21);
                canvas.DrawLine(8, 21, 16, 21);
                break;
            default:
                canvas.DrawPath(new PathF().MoveTo(3, 15).LineTo(3, 20).LineTo(21, 20).LineTo(21, 15));
                canvas.DrawLine(12, 3, 12, 15);
                canvas.DrawPath(mark == PremiumMark.Export
                    ? new PathF().MoveTo(7, 8).LineTo(12, 3).LineTo(17, 8)
                    : new PathF().MoveTo(7, 10).LineTo(12, 15).LineTo(17, 10));
                break;
        }
        canvas.RestoreState();
    }
}
