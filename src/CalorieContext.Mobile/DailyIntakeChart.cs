using System.Globalization;

namespace CalorieContext.Mobile;

internal readonly record struct DailyBar(DateOnly Date, double? Amount, TrendCoverage Coverage, double? Goal = null);

internal sealed class DailyIntakeChart(Func<double, string> formatValue) : IDrawable
{
    private static readonly Color LightInk = Color.FromArgb("#261C28");
    private static readonly Color DarkInk = Color.FromArgb("#FFFBFE");
    private static readonly Color LightBar = Color.FromArgb("#507460");
    private static readonly Color DarkBar = Color.FromArgb("#9CC8A9");
    private static readonly Color LightGuide = Color.FromArgb("#DCCED9");
    private static readonly Color DarkGuide = Color.FromArgb("#635464");
    private static readonly Color LightReference = Color.FromArgb("#885685");
    private static readonly Color DarkReference = Color.FromArgb("#D4A8CD");
    private static readonly Color LightAverage = Color.FromArgb("#285F68");
    private static readonly Color DarkAverage = Color.FromArgb("#A8DDE3");

    internal IReadOnlyList<DailyBar> Days { get; set; } = [];
    internal void SetNutrition(IEnumerable<DailyNutrientTotal> days) =>
        Days = days.Select(day => new DailyBar(day.Date, day.Logged.Subtotal, day.Coverage)).ToArray();
    internal double? Reference { get; set; }
    internal double? Average { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (Days.Count == 0 || dirtyRect.Width <= 0 || dirtyRect.Height <= 64)
            return;

        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var ink = dark ? DarkInk : LightInk;
        var sage = dark ? DarkBar : LightBar;
        var guide = dark ? DarkGuide : LightGuide;
        var reference = dark ? DarkReference : LightReference;
        const float labelSize = 11;
        float baseline = dirtyRect.Bottom - 37;
        float plotHeight = baseline - dirtyRect.Top - 18;
        float slot = dirtyRect.Width / Days.Count;
        double peak = Math.Max(1, Days.Max(day => day.Amount.GetValueOrDefault()));
        double scale = Math.Max(Math.Max(peak, Average.GetValueOrDefault()),
            Math.Max(Reference.GetValueOrDefault(), Days.Max(day => day.Goal.GetValueOrDefault())));
        canvas.Antialias = true;
        canvas.FontColor = ink;
        canvas.FontSize = labelSize;
        canvas.StrokeSize = 1;
        canvas.StrokeColor = guide;
        canvas.DrawLine(dirtyRect.Left, baseline, dirtyRect.Right, baseline);

        float GuideY(double? value) => value.HasValue
            ? baseline - (float)(value.Value / scale) * plotHeight : float.NegativeInfinity;
        var targetY = GuideY(Reference);
        var averageY = GuideY(Average);
        if (Reference.HasValue)
            DrawGuide(canvas, dirtyRect, targetY, reference, [4, 4]);
        if (Average.HasValue)
            DrawGuide(canvas, dirtyRect, averageY, dark ? DarkAverage : LightAverage, [1.5f, 3]);

        var culture = CultureInfo.CurrentCulture;
        for (int index = 0; index < Days.Count; index++)
        {
            var day = Days[index];
            float x = dirtyRect.Left + index * slot;
            var coverage = day.Coverage;
            // A daily goal may change or disappear partway through the week.
            var dayTargetY = day.Goal.HasValue ? GuideY(day.Goal) : targetY;
            if (day.Goal.HasValue)
                DrawGuide(canvas, new RectF(x, dirtyRect.Top, slot, dirtyRect.Height), dayTargetY, reference, [4, 4]);
            if (coverage is TrendCoverage.Complete or TrendCoverage.Partial)
            {
                double amount = day.Amount.GetValueOrDefault();
                bool partial = coverage == TrendCoverage.Partial;
                float height = (float)(amount / scale) * plotHeight;
                DrawBar(canvas, x, slot, baseline, height, amount, partial, partial ? reference : sage);
                string text = formatValue(amount);
                float measured = canvas.GetStringSize(text, Microsoft.Maui.Graphics.Font.Default, labelSize).Width;
                if (measured * 9 / labelSize <= slot - 2)
                {
                    if (measured > slot - 2) canvas.FontSize = 9;
                    // Work upwards so clearing the lower guide cannot put text through the higher one.
                    float y = baseline - height - 17;
                    y = AboveGuide(y, Math.Max(dayTargetY, averageY));
                    y = AboveGuide(y, Math.Min(dayTargetY, averageY));
                    DrawLabel(canvas, text, x, y, slot);
                    canvas.FontSize = labelSize;
                }
            }
            else if (coverage == TrendCoverage.Unavailable)
                DrawLabel(canvas, "?", x, baseline - 17, slot);

            string weekday = day.Date.ToString("ddd", culture);
            if (canvas.GetStringSize(weekday, Microsoft.Maui.Graphics.Font.Default, labelSize).Width > slot - 2)
                weekday = culture.DateTimeFormat.GetShortestDayName(day.Date.DayOfWeek);
            DrawLabel(canvas, weekday, x, baseline + 4, slot);
            DrawLabel(canvas, day.Date.ToString("%d", culture), x, baseline + 18, slot);
        }
    }

    private static float AboveGuide(float top, float guide) =>
        guide >= top && guide < top + 17 ? guide - 17 : top;

    private static void DrawGuide(ICanvas canvas, RectF bounds, float y, Color color, float[] pattern)
    {
        canvas.SaveState();
        canvas.StrokeColor = color;
        canvas.StrokeSize = 1.5f;
        canvas.StrokeDashPattern = pattern;
        canvas.DrawLine(bounds.Left, y, bounds.Right, y);
        canvas.RestoreState();
    }

    private static void DrawBar(ICanvas canvas, float x, float slot, float baseline, float height, double amount, bool partial, Color color)
    {
        canvas.FillColor = color;
        canvas.StrokeColor = color;
        canvas.StrokeSize = 1.5f;
        float center = x + slot / 2;
        if (amount == 0)
        {
            if (partial)
                canvas.DrawCircle(center, baseline, 3);
            else
                canvas.FillCircle(center, baseline, 3);
            return;
        }

        float width = slot * 0.56f;
        height = Math.Max(height, 2);
        float left = center - width / 2;
        float radius = Math.Min(4, height / 2);
        if (partial)
            canvas.DrawRoundedRectangle(left, baseline - height, width, height, radius);
        else
            canvas.FillRoundedRectangle(left, baseline - height, width, height, radius);
    }

    private static void DrawLabel(ICanvas canvas, string text, float x, float y, float width) =>
        canvas.DrawString(text, x, y, width, 15, HorizontalAlignment.Center, VerticalAlignment.Center, TextFlow.ClipBounds);
}
