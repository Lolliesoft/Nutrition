namespace CalorieContext.Mobile;

// Artwork only. The sheet supplies the accessible goal, amounts, message and actions.
internal sealed class GoalArt : GraphicsView, IDrawable
{
    private const string Burst = "GoalCelebration";
    private static readonly Color Gold = Color.FromArgb("#FFC83C");
    private static readonly Color Vanilla = Color.FromArgb("#FFF9CC");
    private static readonly Color Copper = Color.FromArgb("#BA6714");
    private static readonly Color Coral = Color.FromArgb("#FF7559");
    private static readonly Color Lilac = Color.FromArgb("#AB8BF6");
    private static readonly Color Night = Color.FromArgb("#121D3A");
    private static readonly LinearGradientPaint Rim = new()
    {
        StartPoint = new(.2, 0), EndPoint = new(.72, 1),
        GradientStops = [new(0, Vanilla), new(.31f, Gold), new(.66f, Color.FromArgb("#FFF394")),
            new(1, Color.FromArgb("#F4971A"))]
    };
    private static readonly PathF Spark = PathBuilder.Build("M0 -10 Q1 -1 8 0 Q1 1 0 10 Q-1 1 -8 0 Q-1 -1 0 -10 Z");
    private static readonly PathF Tails = PathBuilder.Build(
        "M-34 24 L1 37 L-20 86 L-30 69 L-50 72 Z M34 24 L-1 37 L20 86 L30 69 L50 72 Z");
    private static readonly PathF Stripe = PathBuilder.Build(
        "M-31 32 L-25 35 L-40 70 L-46 71 Z M31 32 L25 35 L40 70 L46 71 Z");
    private static readonly PathF Star = PathBuilder.Build(
        "M0 -28 L9 -10 L29 -7 L14 7 L18 27 L0 18 L-18 27 L-14 7 L-29 -7 L-9 -10 Z");
    private static readonly PathF Foot = PathBuilder.Build(
        "M-6 4 C-5 -1 -11 -7 -8 -15 C-5 -23 4 -23 7 -16 C10 -10 7 0 5 4 Z M-6 8 H5 V11 C5 21 -6 21 -6 11 Z");
    private static readonly PathF Moon = PathBuilder.Build(
        "M8 -24 C-9 -31 -28 -16 -25 3 C-22 27 9 34 23 10 C2 16 -7 -10 8 -24 Z");
    private static readonly PathF Flame = PathBuilder.Build(
        "M-5 -28 Q11 -21 9 -6 Q15 -8 14 -15 C30 5 19 24 0 24 C-23 24 -25 0 -13 -11 Q-13 -4 -8 -3 Q0 -15 -5 -28 Z");
    private static readonly PathF Shoe = PathBuilder.Build(
        "M-26 -14 Q-18 -8 -11 -16 L6 -4 L25 3 Q31 5 28 13 L-26 13 Z");
    private static readonly PathF Cup = PathBuilder.Build(
        "M-18 -20 H18 C18 0 11 9 0 9 C-11 9 -18 0 -18 -20 Z M-4 6 H4 V17 H-4 Z M-12 16 H12 L14 22 H-14 Z");
    private static readonly PathF Brush = PathBuilder.Build(
        "M0 67 L176 21 L25 76 L347 32 L145 98 L310 86 L5 140 L135 91 L0 111 Z M60 43 L240 9 L97 42 L6 58 Z");
    private static readonly PathF Swash = PathBuilder.Build(
        "M48 116 L149 98 L300 93 L288 97 L309 98 L272 103 L282 104 L144 123 L88 135 L111 126 L71 130 L105 119 L54 122 Z");
    // Hand lettering keeps the same silhouette on every device without a bundled typeface.
    private static readonly PathF Keep = PathBuilder.Build(
        "M3 0 L1 35 M25 -2 L5 17 L24 35 M56 0 L34 1 L33 35 L56 33 M34 18 L50 17 M87 -1 L65 0 L64 34 L87 33 " +
        "M66 17 L82 16 M96 35 L97 1 Q121 -3 120 8 Q119 19 98 22");
    private static readonly PathF Going = PathBuilder.Build(
        "M30 3 Q25 -3 15 2 Q1 9 2 30 Q4 46 27 36 L30 21 L18 22 M56 1 C42 -1 35 33 44 38 C53 43 66 28 66 12 Q66 0 56 1 Z " +
        "M79 1 L77 40 M92 39 L95 1 L115 37 L119 -2 M159 3 Q153 -3 142 2 Q129 9 130 30 Q131 46 155 36 L158 21 L146 22 M176 0 L172 24 M170 37 V38");
    private static readonly PathF Goal = PathBuilder.Build(
        "M32 4 Q25 -3 15 2 Q0 9 2 31 Q4 49 29 39 L32 22 L19 23 M60 0 C42 0 37 45 53 45 C69 45 75 0 60 0 Z " +
        "M78 44 L100 0 L113 44 M86 32 L108 30 M130 0 L128 44 L154 42 M175 0 L170 27 M168 42 V43");

    private readonly GoalIcon icon;
    private readonly Color deep, bright, highlight;
    private readonly Color[] confetti;
    private readonly LinearGradientPaint face, ribbon, background;
    private float progress = 1;
    private bool Graffiti => icon is GoalIcon.Milestone or GoalIcon.Reached;

    public GoalArt(GoalIcon icon, bool animate)
    {
        this.icon = icon;
        var palette = (Application.Current as App)?.Palette ?? BrandPalette.Default;
        var (tile, ring, ink) = palette.GetColors();
        var tone = palette.LightTile ? ink : tile;
        bright = palette.LightTile ? tile : ring;
        deep = Mix(tone, Night, .52f);
        var mid = Mix(tone, bright, .31f);
        highlight = Color.FromArgb(palette.Key == "ocean_blue" ? "#DFFF79" : "#FFE883");
        confetti = [Coral, Gold, bright, Lilac, mid, highlight];
        ribbon = Gradient(mid, deep);
        face = icon switch
        {
            GoalIcon.Weight => Gradient(Color.FromArgb("#FFF08A"), Color.FromArgb("#FF9E1C")),
            GoalIcon.Sleep => Gradient(Mix(Color.FromArgb("#566FA9"), tone, .28f), Night),
            _ => Gradient(mid, deep)
        };
        background = icon == GoalIcon.Sleep ? Gradient(Night, Mix(Color.FromArgb("#375783"), tone, .28f))
            : Graffiti ? Gradient(deep, mid)
            : Gradient(bright.WithAlpha(.2f), bright.WithAlpha(0));
        HeightRequest = 180;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Drawable = this;
        if (animate) Loaded += (_, _) => Replay();
        Unloaded += (_, _) => Stop();
    }

    private static Color Mix(Color a, Color b, float t) =>
        new(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t);

    private static LinearGradientPaint Gradient(Color top, Color bottom) => new()
    {
        StartPoint = new(.35, 0), EndPoint = new(.6, 1),
        GradientStops = [new(0, top), new(1, bottom)]
    };

    private void Stop()
    {
        this.AbortAnimation(Burst);
        progress = 1;
        Invalidate();
    }

    public void Replay()
    {
        Stop();
        if (!IsLoaded || !StreakMedal.AllowsMotion) return;
        new Animation(t =>
        {
            progress = (float)t;
            Invalidate();
        }).Commit(this, Burst, rate: 22, length: icon == GoalIcon.Sleep ? 2100u : 1620u);
    }

    public void Draw(ICanvas c, RectF bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        c.SaveState();
        c.Antialias = true;
        c.ClipRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        c.SaveState();
        c.SetFillPaint(background, bounds);
        c.FillRectangle(bounds);
        c.RestoreState();
        float scale = Math.Min(bounds.Width / 356, bounds.Height / 170);
        c.Translate(bounds.Center.X, bounds.Center.Y);
        c.Scale(scale, scale);
        c.StrokeLineCap = LineCap.Round;
        c.StrokeLineJoin = LineJoin.Round;
        if (icon == GoalIcon.Sleep) NightSky(c);
        else
        {
            Spray(c);
            float t = Math.Min(progress * 4, 1);
            float pulse = t < .56f ? .78f + .5f * t : 1 + .136f * (1 - t);
            c.Scale(pulse, pulse);
        }
        if (Graffiti) Lettering(c);
        else Medal(c);
        c.RestoreState();
    }

    private void Spray(ICanvas c)
    {
        // Stable trajectories per piece. Only elapsed time changes between frames.
        int count = Graffiti || icon == GoalIcon.Combined ? 76 : 48;
        for (int i = 0; i < count; i++)
        {
            int side = i % 2 == 0 ? 1 : -1;
            float x, y, angle;
            if (i < 16)
            {
                x = side * (113 + i * 37 % 53);
                y = i * 31 % 135 - 66;
                angle = i * 1.8f;
            }
            else
            {
                if (progress >= 1) break;
                float t = (progress - i * 13 % 21 / 100f) * 1.35f;
                if (t is <= 0 or >= 1) continue;
                x = side * (178 - (42 + i * 37 % 152) * (1 - MathF.Exp(-3 * t)));
                y = 76 - (70 + i * 61 % 132) * 4 * t * (1 - t) + 42 * t * t;
                angle = i + t * (i % 2 == 0 ? -17 : 12);
                c.Alpha = Math.Min(1, (1 - t) * 5);
            }
            var color = confetti[i % confetti.Length];
            if (i % 5 == 1) Shine(c, x, y, .85f, color);
            else
            {
                c.StrokeColor = color;
                c.StrokeSize = 4 + i % 3;
                c.DrawLine(x, y, x + 6 * MathF.Cos(angle), y + 7 * MathF.Sin(angle));
            }
        }
        c.Alpha = 1;
    }

    private void NightSky(ICanvas c)
    {
        for (int i = 0; i < 24; i++)
        {
            float x = (i % 2 == 0 ? -1 : 1) * (65 + i * 37 % 104);
            float y = i * 41 % 143 - 71;
            float pulse = MathF.Sin(i * 2.4f + progress * MathF.Tau);
            c.Alpha = .77f + .23f * pulse;
            if (i % 3 == 1) Shine(c, x, y, .73f + pulse * .28f, i % 2 == 0 ? Vanilla : Colors.White);
            else
            {
                c.FillColor = bright;
                c.FillCircle(x, y, 1.6f + pulse * .7f);
            }
        }
        c.Alpha = 1;
    }

    private static void Shine(ICanvas c, float x, float y, float size, Color color)
    {
        c.SaveState();
        c.Translate(x, y);
        c.Scale(size, size);
        c.FillColor = color;
        c.FillPath(Spark);
        c.RestoreState();
    }

    private void Medal(ICanvas c)
    {
        c.Translate(0, -15);
        c.SaveState();
        c.SetFillPaint(ribbon, new RectF(-50, 24, 100, 62));
        c.FillPath(Tails);
        c.RestoreState();
        c.FillColor = bright;
        c.FillPath(Stripe);
        c.FillColor = Copper;
        c.FillCircle(0, 4, 52);
        c.SaveState();
        c.SetFillPaint(Rim, new RectF(-52, -52, 104, 104));
        c.FillCircle(0, 0, 52);
        c.RestoreState();
        c.FillCircle(0, 0, 43);
        c.SaveState();
        c.SetFillPaint(face, new RectF(-41, -40, 82, 82));
        c.FillCircle(0, 1, 41);
        c.RestoreState();
        c.StrokeColor = Colors.White.WithAlpha(.52f);
        c.StrokeDashPattern = [1, 4.7f];
        c.StrokeSize = 1.5f;
        c.DrawCircle(0, 1, 36);
        c.StrokeDashPattern = null;
        Shine(c, -38, -33, 1.3f, Colors.White);
        Shine(c, 40, 28, .88f, Colors.White);
        c.FillColor = c.StrokeColor = Colors.White;
        c.StrokeSize = 4;
        switch (icon)
        {
            case GoalIcon.Sleep:
                c.FillColor = Vanilla;
                c.FillPath(Moon);
                Shine(c, 14, -10, .8f, Vanilla);
                Shine(c, 24, -20, .35f, Colors.White);
                break;
            case GoalIcon.Weight:
                c.FillColor = Copper;
                c.FillPath(Star);
                c.Translate(0, -3);
                c.FillColor = Vanilla;
                c.FillPath(Star);
                break;
            case GoalIcon.Steps:
                c.Rotate(15);
                c.Translate(-10, 6);
                c.FillPath(Foot);
                c.Translate(20, -12);
                c.Scale(-1, 1);
                c.FillPath(Foot);
                break;
            case GoalIcon.Minutes:
                c.DrawCircle(0, 4, 20);
                c.DrawLine(0, -7, 0, 4);
                c.DrawLine(0, 4, 10, 10);
                c.DrawLine(-6, -23, 6, -23);
                c.DrawLine(0, -23, 0, -17);
                c.DrawLine(15, -10, 19, -14);
                break;
            case GoalIcon.Running:
                c.Rotate(-16);
                c.FillPath(Shoe);
                c.StrokeColor = deep;
                c.StrokeSize = 2.6f;
                c.DrawLine(-27, 7, 28, 7);
                c.DrawLine(-6, -13, -10, -7);
                c.DrawLine(0, -9, -4, -4);
                break;
            case GoalIcon.Energy:
                c.FillPath(Flame);
                c.FillColor = Gold;
                c.FillCircle(0, 10, 8);
                break;
            case GoalIcon.Distance:
                c.DrawCircle(-18, 17, 6);
                c.DrawLine(-12, 17, 10, 17);
                c.DrawArc(2, 1, 16, 16, 90, -90, true, false);
                c.DrawLine(10, 1, -10, 1);
                c.DrawArc(-18, -15, 16, 16, -90, -270, true, false);
                c.DrawLine(-10, -15, 12, -15);
                c.FillCircle(18, -15, 7);
                break;
            case GoalIcon.Sessions:
                c.DrawRoundedRectangle(-21, -17, 42, 38, 5);
                c.DrawLine(-11, -22, -11, -13);
                c.DrawLine(11, -22, 11, -13);
                c.DrawLine(-21, -6, 21, -6);
                c.DrawLine(-9, 6, -3, 12);
                c.DrawLine(-3, 12, 9, 1);
                break;
            case GoalIcon.Combined:
                c.StrokeColor = c.FillColor = Vanilla;
                c.DrawCircle(-16, -7, 9);
                c.DrawCircle(16, -7, 9);
                c.FillPath(Cup);
                break;
        }
    }

    private void Lettering(ICanvas c)
    {
        c.Translate(-178, -72);
        c.FillColor = deep.WithAlpha(.58f);
        c.FillPath(Brush);
        c.FillColor = bright;
        c.FillPath(Swash);
        c.StrokeColor = Colors.White;
        c.StrokeSize = 4;
        c.DrawLine(89, 45, 77, 31);
        c.DrawLine(96, 34, 93, 21);
        c.DrawLine(276, 45, 293, 34);
        c.DrawLine(280, 55, 301, 56);
        if (icon == GoalIcon.Reached) Word(Goal, 80, 59, 1.17f, highlight);
        else
        {
            Word(Keep, 125, 25, 1, Vanilla);
            Word(Going, 90, 79, 1, highlight);
        }

        void Word(PathF path, float x, float y, float scale, Color color)
        {
            c.SaveState();
            c.Translate(x, y);
            c.Scale(scale, scale);
            c.Rotate(-7);
            c.ConcatenateTransform(System.Numerics.Matrix3x2.CreateSkew(-.28f, 0));
            c.StrokeLineCap = LineCap.Square;
            c.StrokeColor = deep;
            c.StrokeSize = 16;
            c.Translate(2, 5);
            c.DrawPath(path);
            c.Translate(-2, -5);
            c.StrokeSize = 9;
            c.StrokeColor = color;
            c.DrawPath(path);
            c.RestoreState();
        }
    }
}
