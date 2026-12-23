namespace CalorieContext.Mobile;

// The labels are native controls. Draw only the decoration, in the space left by the labels.
internal sealed class ActivityBanner : GraphicsView, IDrawable
{
    private static readonly BindableProperty SurfaceProperty = BindableProperty.Create(
        "Surface", typeof(Color), typeof(ActivityBanner), Colors.Transparent,
        propertyChanged: (view, _, _) => ((ActivityBanner)view).Invalidate());

    private ActivityArt art;
    private float textWidth;

    public ActivityBanner()
    {
        Drawable = this;
        SetDynamicResource(SurfaceProperty, "PageSurface");
    }

    internal void Show(ActivityArt next)
    {
        if (art == next) return;
        art = next;
        Invalidate();
    }

    internal void SetTextWidth(double width)
    {
        if (width <= 0 || textWidth == (float)width) return;
        textWidth = (float)width;
        Invalidate();
    }

    private static Color Mix(Color a, Color b, float t) =>
        new(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t);

    private static LinearGradientPaint Gradient(Color start, Color end, bool vertical = false) => new()
    {
        StartPoint = new(0, 0), EndPoint = vertical ? new(0, 1) : new(1, 0),
        GradientStops = [new(0, start), new(1, end)]
    };

    public void Draw(ICanvas canvas, RectF bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var app = Application.Current as App;
        var palette = app?.Palette ?? BrandPalette.Default;
        var (tile, ring, ink) = palette.GetColors();
        var deep = palette.LightTile ? ink : tile;
        var accent = palette.LightTile ? tile : ring;
        bool dark = app?.RequestedTheme == AppTheme.Dark;
        var left = Mix(deep, Colors.Black, dark ? .40f : .22f);
        var right = Mix(deep, accent, dark ? .30f : .41f);
        float safe = Math.Clamp(textWidth + 6, bounds.Width * .49f, bounds.Width * .78f);

        canvas.SaveState();
        canvas.Antialias = true;
        canvas.FillColor = left;
        canvas.FillRectangle(bounds);
        var area = new RectF(bounds.X + safe - 1, bounds.Y, bounds.Width - safe + 1, bounds.Height);
        canvas.SaveState();
        canvas.SetFillPaint(Gradient(left, right), area);
        canvas.FillRectangle(area);
        canvas.RestoreState();

        // Right-align the original 368 × 130 drawing with a uniform scale, even in landscape.
        float scale = Math.Min((bounds.Width - safe) / 182, bounds.Height / 130);
        canvas.Translate(bounds.Right - 368 * scale, bounds.Center.Y - 65 * scale);
        canvas.Scale(scale, scale);
        new Illustration(canvas, deep, accent, palette.Key == "ocean_blue").Draw(art);
        canvas.RestoreState();

        // Fade the lane markings behind the number. All foreground equipment starts after the fade.
        var fade = new RectF(bounds.X, bounds.Y, safe + 7 * scale, bounds.Height);
        canvas.SaveState();
        canvas.SetFillPaint(new LinearGradientPaint
        {
            StartPoint = new(0, 0), EndPoint = new(1, 0),
            GradientStops = [new(0, left), new((safe - 4 * scale) / fade.Width, left), new(1, left.WithAlpha(0))]
        }, fade);
        canvas.FillRectangle(fade);
        canvas.RestoreState();
    }

    private sealed class Illustration(ICanvas c, Color deep, Color accent, bool ocean)
    {
        private readonly Color ink = Mix(deep, Color.FromArgb("#061329"), .68f);
        private readonly Color edge = Mix(deep, accent, .36f);
        private readonly Color bright = Mix(accent, Colors.White, .13f);
        private readonly Color flash = ocean ? Color.FromArgb("#E7FF79") : Mix(accent, Colors.White, .69f);
        private readonly Color mist = Mix(accent, Colors.White, .79f);

        private void Fill(Color color, string path)
        {
            c.FillColor = color;
            c.FillPath(PathBuilder.Build(path));
        }

        private void Shade(Color top, Color bottom, RectF box, string path)
        {
            c.SaveState();
            c.SetFillPaint(Gradient(top, bottom, true), box);
            c.FillPath(PathBuilder.Build(path));
            c.RestoreState();
        }

        private void Line(Color color, float width, string path)
        {
            c.StrokeColor = color;
            c.StrokeSize = width;
            c.DrawPath(PathBuilder.Build(path));
        }

        private void Glint(float x, float y, float size = 1)
        {
            c.SaveState();
            c.Translate(x, y);
            c.Scale(size, size);
            Fill(Colors.White, "M0 -7 Q1 -1 6 0 Q1 1 0 7 Q-1 1 -6 0 Q-1 -1 0 -7 Z");
            c.RestoreState();
        }

        internal void Draw(ActivityArt kind)
        {
            c.StrokeLineCap = LineCap.Round;
            c.StrokeLineJoin = LineJoin.Round;
            c.FillColor = accent.WithAlpha(.12f);
            c.FillCircle(289, 65, 90);
            c.FillCircle(289, 65, 70);
            Fill(bright.WithAlpha(.10f), "M145 130 L258 0 H308 L189 130 Z M300 130 L375 42 V92 L339 130 Z");
            Line(mist.WithAlpha(.22f), 1, "M158 112 L258 0 M302 142 L375 60");
            switch (kind)
            {
                case ActivityArt.Shoe: Shoe(); break;
                case ActivityArt.Hockey: Hockey(); break;
                case ActivityArt.Bicycle: Bicycle(); break;
                case ActivityArt.Dumbbell:
                    Line(flash, 24, "M210 95 L348 39");
                    Line(bright, 2, "M202 75 L343 18 M218 114 L360 57");
                    Dumbbell(278, 65, -27, 1.13f);
                    Glint(246, 31);
                    Glint(257, 24, .56f);
                    Glint(330, 88, .82f);
                    break;
                default: SportsKit(); break;
            }
        }

        private void Shoe()
        {
            Line(bright.WithAlpha(.48f), 2, "M170 72 L248 55 M173 91 L266 68 M192 103 L260 87");
            Fill(flash, "M176 121 Q280 117 373 75 V88 Q270 123 176 121 Z");
            Line(mist.WithAlpha(.7f), 1.6f, "M208 126 Q302 120 370 95");
            c.SaveState();
            c.Translate(201, 25);
            c.Rotate(-13, 76, 40);
            Line(bright, 4, "M17 6 Q11 -5 8 1 Q5 4 15 17");
            Fill(ink, "M13 9 Q17 3 25 6 Q36 11 45 7 L50 3 L48 0 Q55 -7 63 5 L90 30 L134 48 Q151 51 152 60 L128 70 L8 59 L6 42 L10 19 Z");
            Shade(mist, accent, new(5, 6, 147, 58), "M7 40 L11 13 Q13 3 22 9 Q33 19 48 11 L55 6 L88 32 L122 44 Q148 47 151 58 L134 64 L60 59 L8 52 Z");
            Fill(edge, "M11 13 L24 20 L37 42 L20 49 L6 43 Z M50 11 L55 5 L93 32 L86 40 L73 36 Z");
            Fill(flash, "M8 26 L25 33 L29 40 L7 35 Z");
            Fill(ink, "M7 35 Q25 39 43 35 L71 54 L79 62 L8 53 Q3 46 7 35 Z");
            Line(Colors.White, 3, "M57 7 L49 17 M64 13 L55 23 M72 19 L62 28 M80 25 L69 33 M87 31 L78 37");
            Fill(flash, "M28 39 L51 26 L61 32 L37 46 Z M45 47 L65 35 L73 40 L53 53 Z");
            Fill(edge, "M62 56 L82 40 L99 46 L92 50 L80 47 L73 57 Z M114 57 Q128 47 141 51 Q151 54 152 59 L134 65 Z");
            Line(edge.WithAlpha(.6f), 1.6f, "M101 49 L97 53 M106 50 L102 54 M111 50 L107 54 M116 50 L112 54");
            Shade(Colors.White, mist, new(3, 46, 151, 32), "M5 47 Q17 51 31 48 C59 43 70 63 111 60 Q134 60 152 55 L154 62 Q147 80 94 78 L67 75 L49 70 L9 71 Q0 65 5 47 Z");
            Fill(edge.WithAlpha(.53f), "M5 53 L38 52 L44 55 L14 59 L6 58 Z M63 60 Q92 71 139 65 Q110 76 82 69 L71 66 Z");
            Fill(ink, "M6 67 L45 65 L52 70 L42 74 L13 75 Q5 74 6 67 Z M71 71 Q117 80 154 60 Q155 72 123 79 Q90 83 73 78 Z");
            Line(flash, 2, "M11 72 H20 M28 71 L39 70 M93 77 H104 M114 76 L123 75 M133 73 L140 70");
            c.RestoreState();
            Glint(312, 31);
            Glint(322, 38, .53f);
        }

        private void Hockey()
        {
            Fill(mist.WithAlpha(.32f), "M130 79 Q234 67 369 72 V135 H130 Z");
            Fill(mist.WithAlpha(.7f), "M130 77 Q207 63 369 66 V72 Q213 69 130 80 Z");
            Fill(accent.WithAlpha(.22f), "M200 0 H238 L304 74 H252 Z M350 0 H369 V45 L324 72 H286 Z");
            Line(mist.WithAlpha(.8f), 3, "M213 24 H218 M224 24 H229 M235 24 H240 M322 24 H327 M333 24 H338 M344 24 H349");
            c.StrokeColor = mist.WithAlpha(.53f);
            c.StrokeSize = 1.6f;
            c.DrawEllipse(183, 94, 168, 34);
            Line(mist.WithAlpha(.6f), 1, "M192 90 L348 79 M219 114 L198 116 M306 116 L377 108 M178 124 L287 110");
            c.FillColor = ink.WithAlpha(.35f);
            c.FillEllipse(215, 103, 126, 12);
            Fill(ink, "M181 -20 H200 L284 80 Q288 85 296 83 L341 72 Q355 69 354 83 L352 90 Q351 93 346 94 L293 105 Q279 108 272 95 Z");
            Fill(edge, "M194 -20 L282 86 L276 90 L185 -20 Z");
            Fill(flash, "M200 -17 L283 80 L281 84 L194 -17 Z");
            Fill(accent, "M235 28 L266 65 L253 68 L230 40 Z M257 71 L268 68 L274 75 L263 78 Z");
            Shade(Colors.White, mist, new(290, 72, 64, 31), "M290 84 L342 72 Q354 71 354 82 L352 88 Q351 92 346 93 L297 103 Z");
            Line(edge.WithAlpha(.72f), 1.5f, "M300 82 L305 101 M309 80 L314 99 M318 78 L323 97 M327 76 L332 95 M336 74 L341 93 M345 73 L350 91");
            c.SaveState();
            c.Translate(234, 97);
            c.Rotate(9);
            Fill(ink, "M-34 -4 H34 V8 C34 23 -34 23 -34 8 Z");
            Fill(edge, "M-34 1 C-34 15 34 15 34 1 V6 C34 20 -34 20 -34 6 Z");
            c.FillColor = ink;
            c.FillEllipse(-34, -15.5f, 68, 23);
            c.StrokeColor = bright;
            c.DrawEllipse(-34, -15.5f, 68, 23);
            c.StrokeColor = edge;
            c.DrawEllipse(-22, -11, 44, 14);
            c.RestoreState();
            Glint(315, 60);
        }

        private void Bicycle()
        {
            Fill(accent.WithAlpha(.45f), "M130 123 Q286 124 380 114 V137 H130 Z");
            Wheel(225);
            Wheel(322);
            Line(ink, 2, "M265 84 L225 81 V90 L266 94 Z");
            Line(bright, 4, "M225 85 L252 43 L266 89 L225 85");
            Line(flash, 6, "M252 43 L306 36 L309 48 L266 89 L252 43");
            Line(ink, 6, "M252 43 L247 26 M304 36 L300 24 L317 20 M310 49 L322 85");
            Line(ink, 7, "M238 25 L260 26 M314 20 Q337 19 330 33 L322 37");
            Line(bright, 1.6f, "M237 23 L257 24 M318 18 Q334 17 332 28 M312 52 L323 81");
            c.FillColor = ink;
            c.FillCircle(266, 89, 9);
            c.DrawCircle(266, 89, 9);
            Line(mist, 3, "M258 76 L273 101");
            Line(ink, 4, "M267 102 H280");

            void Wheel(float x)
            {
                c.SaveState();
                c.Translate(x, 85);
                Line(mist.WithAlpha(.55f), 1, "M0 -32 V32 M-32 0 H32 M-23 -23 L23 23 M-23 23 L23 -23 M-12 -30 L12 30 M12 -30 L-12 30 M-30 -12 L30 12 M-30 12 L30 -12");
                c.StrokeColor = ink;
                c.StrokeSize = 7;
                c.DrawCircle(0, 0, 33);
                c.StrokeColor = bright;
                c.StrokeSize = 1.8f;
                c.DrawCircle(0, 0, 29);
                c.FillColor = mist;
                c.FillCircle(0, 0, 5);
                c.RestoreState();
            }
        }

        private void Dumbbell(float x, float y, float angle, float scale)
        {
            c.SaveState();
            c.Translate(x, y);
            c.Rotate(angle);
            c.Scale(scale, scale);
            Shade(Colors.White, edge, new(-40, -7, 80, 14), "M-40 -7 H40 V7 H-40 Z");
            Line(ink.WithAlpha(.5f), 1.2f, "M-14 -7 L-10 7 M-9 -7 L-5 7 M-4 -7 L0 7 M1 -7 L5 7 M6 -7 L10 7 M11 -7 L15 7");
            for (int side = 0; side < 2; side++)
            {
                if (side == 1) c.Scale(-1, 1);
                Fill(ink, "M21 -26 H45 L58 -15 V15 L45 26 H21 L11 15 V-15 Z");
                Fill(edge, "M27 -26 H44 L56 -16 H39 Z M39 -16 H56 V16 H39 Z");
                Line(bright, 3, "M28 -26 L40 -16 V16 L28 26");
                Fill(ink, "M39 -21 H54 L65 -12 V12 L54 21 H39 L46 12 V-12 Z");
                Fill(edge, "M39 -21 H54 L65 -12 H46 Z");
                Line(edge, 1.5f, "M55 -21 L65 -12 V12 L55 21 H51 L43 12 V-12 L51 -21 Z");
                c.StrokeColor = bright;
                c.StrokeSize = 2.6f;
                c.DrawEllipse(47.5f, -12, 13, 24);
                c.FillColor = bright;
                c.FillRectangle(52, -3, 4, 6);
            }
            c.RestoreState();
        }

        private void SportsKit()
        {
            Fill(ink.WithAlpha(.26f), "M180 130 Q200 70 364 51 L380 135 Z");
            c.FillColor = ink.WithAlpha(.46f);
            c.FillEllipse(199, 105, 158, 15);
            c.SaveState();
            c.Translate(237, 10);
            c.Rotate(-13, 22, 50);
            c.FillColor = ink;
            c.FillRoundedRectangle(13, 1, 19, 15, 4);
            Shade(mist, accent, new(0, 14, 46, 86), "M8 14 H37 L38 21 Q49 32 45 43 L42 51 Q40 55 45 64 V91 Q45 100 37 100 H8 Q0 100 0 91 V64 Q5 55 2 51 L0 43 Q-3 32 7 21 Z");
            Fill(edge.WithAlpha(.5f), "M26 22 Q38 30 31 51 V99 H39 Q45 98 45 91 V64 Q41 58 43 51 L46 40 Q47 28 36 22 Z");
            Line(Colors.White.WithAlpha(.76f), 3, "M8 40 Q7 30 15 25 M7 64 V86");
            c.FillColor = ink;
            c.FillRoundedRectangle(4, 9, 37, 13, 4);
            Line(edge, 1.6f, "M10 12 V19 M15 12 V19 M20 12 V19 M25 12 V19 M30 12 V19 M35 12 V19");
            Fill(ink, "M24 31 L12 50 H21 L17 64 L33 43 H24 L29 31 Z");
            c.RestoreState();

            c.SaveState();
            c.Translate(312, 70);
            c.Rotate(19);
            var ball = new RectF(-40, -40, 80, 80);
            c.SaveState();
            c.SetFillPaint(Gradient(Color.FromArgb("#FFCA74"), Color.FromArgb("#ED5837"), true), ball);
            c.FillCircle(0, 0, 40);
            c.RestoreState();
            Line(Color.FromArgb("#753026"), 2.5f, "M-6 -39 Q19 1 -6 39 M-39 6 Q-4 -15 39 0 M-34 -20 C-9 -30 -4 12 -25 30 M26 -30 C7 -21 12 12 37 15");
            c.RestoreState();
            Dumbbell(258, 89, -12, .9f);
            Glint(209, 43);
            Glint(218, 36, .48f);
            Glint(291, 19, .74f);
        }
    }
}
