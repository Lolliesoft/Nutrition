namespace CalorieContext.Mobile;

// One short burst around the medal, drawn in the card. No window overlays or
// looping timers. The medal and its message remain even with motion disabled.
internal sealed class StreakMedal : GraphicsView, IDrawable
{
    private const string Burst = "StreakConfetti";
    private static readonly Color Ribbon = Color.FromArgb("#137885");
    private static readonly Color Gold = Color.FromArgb("#E39E32");
    private static readonly Color Ring = Color.FromArgb("#FFDF90");
    private static readonly Color Blue = Color.FromArgb("#0F4966");
    private static readonly Color[] Pieces = [Ribbon, Gold, Color.FromArgb("#5A9DDD"), Color.FromArgb("#E57983")];
    private double progress = 1;
    private bool showConfetti;
    private int days;
    internal static bool AllowsMotion => OperatingSystem.IsAndroidVersionAtLeast(26) &&
        Android.Animation.ValueAnimator.AreAnimatorsEnabled();

    internal StreakMedal(int size)
    {
        HeightRequest = size;
        InputTransparent = true;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Drawable = this;
        Unloaded += (_, _) => Stop();
    }

    internal void Show(int count)
    {
        days = count;
        Stop();
    }

    internal void Stop()
    {
        this.AbortAnimation(Burst);
        progress = 1;
        Invalidate();
    }

    internal void Celebrate(bool confetti)
    {
        Stop();
        if (!AllowsMotion) return;
        showConfetti = confetti;
        new Animation(t =>
        {
            progress = t;
            Invalidate();
        }).Commit(this, Burst, rate: 24, length: confetti ? 1150u : 520u);
    }

    public void Draw(ICanvas canvas, RectF bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        canvas.SaveState();
        canvas.Antialias = true;
        var scale = Math.Min(bounds.Height / 166f, bounds.Width / 168f);
        canvas.Translate(bounds.Center.X, bounds.Center.Y - 13 * scale);
        canvas.Scale(scale, scale);
        if (showConfetti && progress < 1)
        {
            var t = (float)progress;
            canvas.Alpha = Math.Clamp((1 - t) * 3, 0, 1);
            canvas.StrokeSize = 5;
            for (int i = 0; i < 32; i++)
            {
                float angle = i * MathF.Tau / 32;
                float radius = 46 + (130 + i % 5 * 21) * t;
                float x = MathF.Cos(angle) * radius;
                float y = MathF.Sin(angle) * radius * .54f - 100 * t + 181 * t * t;
                canvas.StrokeColor = Pieces[i % Pieces.Length];
                canvas.DrawLine(x, y, x + 10 * MathF.Cos(angle + t * 7), y + 10 * MathF.Sin(angle + t * 7));
            }
            canvas.Alpha = 1;
        }
        if (progress < 1)
        {
            float t = (float)Math.Min(progress * (showConfetti ? 1150d / 520 : 1), 1);
            float pulse = t < .5f ? .84f + .44f * t : 1.12f - .12f * t;
            canvas.Scale(pulse, pulse);
        }
        canvas.FillColor = Ribbon;
        for (int side = -1; side <= 1; side += 2)
        {
            var tail = new PathF().MoveTo(side * 34, 25).LineTo(side * 50, 82).LineTo(side * 22, 70)
                .LineTo(side * 11, 87).LineTo(0, 28);
            canvas.FillPath(tail);
        }
        var seal = new PathF().MoveTo(0, -63);
        for (int i = 1; i < 24; i++)
        {
            float angle = i * MathF.Tau / 24;
            float radius = i % 2 == 0 ? 63 : 58;
            seal.LineTo(MathF.Sin(angle) * radius, -MathF.Cos(angle) * radius);
        }
        canvas.FillColor = Gold;
        canvas.FillPath(seal);
        canvas.FillColor = Ring;
        canvas.FillCircle(0, 0, 54);
        canvas.FillColor = Blue;
        canvas.FillCircle(0, 0, 48);
        canvas.FontSize = days > 99 ? 40 : 53;
        canvas.FontColor = Colors.White;
        canvas.DrawString(days.ToString(), -48, -39, 96, 78, HorizontalAlignment.Center, VerticalAlignment.Center, TextFlow.ClipBounds);
        canvas.RestoreState();
    }
}
