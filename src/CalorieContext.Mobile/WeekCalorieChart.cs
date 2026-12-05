using System.Globalization;

namespace CalorieContext.Mobile;

internal sealed class WeekCalorieChart : IDrawable
{
    private static readonly Color LightInk = Color.FromArgb("#261C28");
    private static readonly Color DarkInk = Color.FromArgb("#FFFBFE");
    private static readonly Color LightBar = Color.FromArgb("#507460");
    private static readonly Color DarkBar = Color.FromArgb("#9CC8A9");
    private static readonly Color LightGuide = Color.FromArgb("#DCCED9");
    private static readonly Color DarkGuide = Color.FromArgb("#635464");
    private static readonly Color LightReference = Color.FromArgb("#885685");
    private static readonly Color DarkReference = Color.FromArgb("#D4A8CD");

    internal DiaryWeek? Week { get; set; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (Week is not { } week || dirtyRect.Width <= 0 || dirtyRect.Height <= 64)
            return;

        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var ink = dark ? DarkInk : LightInk;
        var sage = dark ? DarkBar : LightBar;
        var guide = dark ? DarkGuide : LightGuide;
        var reference = dark ? DarkReference : LightReference;
        const float labelSize = 11;
        float baseline = dirtyRect.Bottom - 37;
        float plotHeight = baseline - dirtyRect.Top - 18;
        float slot = dirtyRect.Width / DiaryWeek.DaysInWeek;
        double peak = Math.Max(1, week.Days.Max(day => day.Calories.Subtotal.GetValueOrDefault()));
        double scale = Math.Max(peak, week.CalorieTarget.GetValueOrDefault());
        canvas.Antialias = true;
        canvas.FontColor = ink;
        canvas.FontSize = labelSize;
        canvas.StrokeSize = 1;
        canvas.StrokeColor = guide;
        canvas.DrawLine(dirtyRect.Left, baseline, dirtyRect.Right, baseline);

        if (week.CalorieTarget is double target)
        {
            float y = baseline - (float)(target / scale) * plotHeight;
            canvas.SaveState();
            canvas.StrokeColor = reference;
            canvas.StrokeDashPattern = [4, 4];
            canvas.DrawLine(dirtyRect.Left, y, dirtyRect.Right, y);
            canvas.RestoreState();
        }

        var culture = CultureInfo.CurrentCulture;
        for (int index = 0; index < week.Days.Count; index++)
        {
            var day = week.Days[index];
            float x = dirtyRect.Left + index * slot;
            if (day.CalorieCoverage is TrendCalorieCoverage.Complete or TrendCalorieCoverage.Partial)
            {
                double amount = day.Calories.Subtotal!.Value;
                bool partial = day.CalorieCoverage == TrendCalorieCoverage.Partial;
                float height = (float)(amount / scale) * plotHeight;
                DrawBar(canvas, x, slot, baseline, height, amount, partial, partial ? reference : sage);
                string text = amount is > 0 and < 1 ? "<1" : amount.ToString("0", culture);
                if (canvas.GetStringSize(text, Microsoft.Maui.Graphics.Font.Default, labelSize).Width <= slot)
                    DrawLabel(canvas, text, x, baseline - height - 17, slot);
            }
            else if (day.CalorieCoverage == TrendCalorieCoverage.Unavailable)
                DrawLabel(canvas, "?", x, baseline - 17, slot);

            DrawLabel(canvas, day.Date.ToString("ddd", culture), x, baseline + 4, slot);
            DrawLabel(canvas, day.Date.ToString("%d", culture), x, baseline + 18, slot);
        }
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
