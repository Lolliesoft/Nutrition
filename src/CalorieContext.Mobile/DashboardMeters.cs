using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal static class DashboardBar
{
    internal static readonly Color OverTarget = Color.FromArgb("#D84047");

    internal static string NutrientTint(NutrientBalance balance) =>
        DiaryProgress.From(balance).OverTarget ? "OverTarget" :
        balance.Met == true || balance.Target?.Maximum == true ? "MealProteinText" : "MealCarbsText";

    internal static ProgressBar? NutrientProgress(NutrientBalance balance)
    {
        if (balance.Fraction is not double fraction) return null;
        var bar = new ProgressBar { Progress = fraction, HeightRequest = 6, Margin = new Thickness(0, 3) };
        bar.SetDynamicResource(ProgressBar.ProgressColorProperty, NutrientTint(balance));
        bar.SetDynamicResource(ProgressBar.BackgroundColorProperty, "ProgressTrack");
        AutomationProperties.SetIsInAccessibleTree(bar, false);
        return bar;
    }
}

// Only the dashboard uses a half ring. The weight and goal charts still use ProgressRing.
internal sealed class CalorieArc : IDrawable
{
    internal DashboardEnergy Energy { get; set; }
    internal Color Track { get; set; } = Colors.Transparent;

    public void Draw(ICanvas canvas, RectF bounds)
    {
        var (radius, stroke, baseline) = ArcLayout.Fit(bounds.Width, bounds.Height);
        if (radius <= 0) return;
        float cx = bounds.Center.X, cy = bounds.Top + baseline;
        canvas.Antialias = true;
        canvas.StrokeSize = stroke;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = Track;
        DrawSegment(1);
        if (Energy.Fraction <= 0) return;
        canvas.StrokeColor = Energy.State switch
        {
            EnergyState.Over => DashboardBar.OverTarget,
            EnergyState.Near => Color.FromArgb("#EFB500"),
            _ => Color.FromArgb("#388373")
        };
        DrawSegment(Energy.Fraction);

        void DrawSegment(double fraction) => canvas.DrawArc(cx - radius, cy - radius, radius * 2, radius * 2,
            180, 180 - (float)(180 * fraction), clockwise: true, closed: false);
    }
}

// Both the dashboard and the unsaved preview use the same scale and colour.
internal sealed class WaterDropView : GraphicsView
{
    private readonly WaterDrop drop = new();
    private static readonly BindableProperty InkProperty = BindableProperty.Create("DropInk", typeof(Color),
        typeof(WaterDropView), Colors.Transparent, propertyChanged: (view, _, value) =>
        {
            var canvas = (WaterDropView)view;
            canvas.drop.Ink = (Color)value;
            canvas.Invalidate();
        });

    public WaterDropView()
    {
        Drawable = drop;
        SetDynamicResource(InkProperty, "HydrationInk");
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Unloaded += (_, _) => this.AbortAnimation("WaterLevel");
    }

    internal void SetLevel(double? ratio, bool animate = true)
    {
        this.AbortAnimation("WaterLevel");
        double next = Math.Clamp(ratio ?? 0, 0, 1);
        if (!animate || ratio is null || next == drop.Fill || !IsLoaded ||
            OperatingSystem.IsAndroidVersionAtLeast(26) && !Android.Animation.ValueAnimator.AreAnimatorsEnabled())
            Paint(next);
        else
            new Animation(Paint, drop.Fill, next, Easing.CubicOut).Commit(this, "WaterLevel", length: 280);

        void Paint(double level) { drop.Fill = level; Invalidate(); }
    }
}

internal sealed class WaterDrop : IDrawable
{
    private static readonly PathF Outline = new PathF().MoveTo(22, 2)
        .CurveTo(18, 10, 2, 23, 2, 34).CurveTo(2, 46, 11, 54, 22, 54)
        .CurveTo(33, 54, 42, 46, 42, 34).CurveTo(42, 23, 26, 10, 22, 2);
    internal double Fill { get; set; }
    internal Color Ink { get; set; } = Colors.Transparent;

    public void Draw(ICanvas canvas, RectF bounds)
    {
        float scale = Math.Min(bounds.Width / 44, bounds.Height / 56);
        if (scale <= 0) return;
        canvas.SaveState();
        canvas.Antialias = true;
        canvas.Translate(bounds.Center.X - 22 * scale, bounds.Center.Y - 28 * scale);
        canvas.Scale(scale, scale);
        canvas.FillColor = Colors.White.WithAlpha(.82f);
        canvas.FillPath(Outline);
        if (Fill > 0)
        {
            canvas.SaveState();
            canvas.ClipPath(Outline);
            float level = 54 - 52 * (float)Fill;
            float wave = Math.Min(5, Math.Min(level - 2, 54 - level));
            var liquid = new PathF().MoveTo(0, level)
                .CurveTo(12, level + wave, 12, level + wave, 22, level)
                .CurveTo(32, level - wave, 32, level - wave, 44, level)
                .LineTo(44, 56).LineTo(0, 56);
            liquid.Close();
            canvas.SetFillPaint(new LinearGradientPaint
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
                GradientStops = [new PaintGradientStop(0, Color.FromArgb("#50CCF2")),
                                 new PaintGradientStop(1, Color.FromArgb("#0989BD"))]
            }, new RectF(0, level - wave, 44, 56 - level + wave));
            canvas.FillPath(liquid);
            canvas.RestoreState();
        }
        canvas.StrokeColor = Ink;
        canvas.StrokeSize = 1.5f;
        canvas.DrawPath(Outline);
        canvas.StrokeColor = Colors.White.WithAlpha(.84f);
        canvas.StrokeSize = 2.5f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.DrawPath(new PathF().MoveTo(9, 35).CurveTo(9, 39, 11, 43, 15, 45));
        canvas.RestoreState();
    }
}
