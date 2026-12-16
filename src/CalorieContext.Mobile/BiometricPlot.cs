using Android.Views;
using NativeView = Android.Views.View;

namespace CalorieContext.Mobile;

// Both plots share calendar positions, including days without readings. Each plot has its own scale.
internal sealed class BiometricPlot(DateOnly first, DateOnly last, BiometricReading[] points,
    bool mini = false, DiaryComparisonDay[]? diary = null) : IDrawable
{
    private float left, width;
    internal DateOnly? Selected { get; set; }
    internal DateOnly? At(float x) => width > 0 ? BiometricComparison.DayAt(first, last, (x - left) / width) : null;

    private float X(DateOnly day) => last == first ? left + width / 2 :
        left + width * (day.DayNumber - first.DayNumber) / (last.DayNumber - first.DayNumber);

    public void Draw(ICanvas canvas, RectF bounds)
    {
        width = 0;
        if (bounds.Width < (mini ? 18 : 130) || bounds.Height < 12) return;
        var app = Application.Current;
        Color Tone(string key) => app?.Resources[key] as Color ?? Colors.Gray;
        var ink = Tone(app?.RequestedTheme == AppTheme.Dark ? "Paper" : "Ink");
        var accent = Tone(points.Length == 0 ? "Accent" : BiometricRow.Tint(points[0].Metric));
        var second = Tone("WaterAccent");
        var grid = Tone("Divider");
        // Reserve half a bar plus a gap between the first day and the Y labels on both charts.
        const float labelWidth = 43, maxBarWidth = 21;
        left = bounds.Left + (mini ? 3 : labelWidth + maxBarWidth / 2 + 5);
        width = bounds.Right - left - (mini ? 3 : 23);
        float top = bounds.Top + (mini ? 5 : 10), bottom = bounds.Bottom - (mini ? 5 : 24);
        if (bottom <= top) return;
        canvas.SaveState();
        canvas.Antialias = true;
        canvas.FontColor = ink;
        canvas.FontSize = 11;
        var low = points.Length > 0 ? points.Min(r => r.Diastolic ?? r.Value) : 0;
        var high = points.Length > 0 ? points.Max(r => r.Value) : 1;
        if (diary != null)
        {
            low = 0;
            high = diary.Max(d => d.Bar) ?? 0;
        }
        float Y(double v) => low == high ? diary == null ? (top + bottom) / 2 : bottom :
            bottom - (float)((v - low) / (high - low)) * (bottom - top);

        if (!mini)
        {
            double[] ticks = low == high ? [low] : diary == null ? [low, low + (high - low) / 2, high] : [low, high];
            foreach (var tick in ticks)
            {
                canvas.StrokeSize = 1;
                canvas.StrokeColor = grid;
                canvas.DrawLine(left, Y(tick), left + width, Y(tick));
                var text = tick >= 10000 ? $"{tick / 1000:0.#}k" : $"{tick:0.##}";
                canvas.DrawString(text, bounds.Left, Y(tick) - 8, labelWidth, 16, HorizontalAlignment.Right, VerticalAlignment.Center);
            }
            if (Selected is DateOnly selected)
            {
                canvas.StrokeColor = accent.WithAlpha(0.6f);
                canvas.StrokeSize = 1.4f;
                canvas.DrawLine(X(selected), top, X(selected), bottom + 2);
            }
            int count = last.DayNumber - first.DayNumber + 1;
            for (int i = 0; i < count; i++)
            {
                if (count > 7 && i != 0 && i != count / 2 && i != count - 1) continue;
                var day = first.AddDays(i);
                string label = count <= 7 ? day.Day.ToString() : day.ToString("MMM d");
                canvas.DrawString(label, X(day) - 28, bottom + 5, 56, 17, HorizontalAlignment.Center, VerticalAlignment.Center);
            }
        }
        if (diary != null)
        {
            float barWidth = Math.Min(maxBarWidth, width / diary.Length * 0.72f);
            foreach (var day in diary)
            {
                if (day.Bar is not double value) continue;
                canvas.FillColor = day.Day == Selected ? second : second.WithAlpha(0.56f);
                float height = Math.Max(2, bottom - Y(value));
                canvas.FillRoundedRectangle(X(day.Day) - barWidth / 2, bottom - height, barWidth, height, Math.Min(3, Math.Min(height, barWidth) / 2));
            }
        }
        else if (points.Length > 0)
        {
            Series(accent, false);
            if (points[0].Diastolic.HasValue) Series(second, true);
        }
        canvas.RestoreState();

        void Series(Color color, bool lower)
        {
            float Position(BiometricReading p) => Y(lower ? p.Diastolic!.Value : p.Value);
            canvas.StrokeColor = color;
            canvas.StrokeSize = mini ? 1.5f : 2.2f;
            if (lower) canvas.StrokeDashPattern = mini ? [3, 2] : [5, 3];
            for (int i = 1; i < points.Length; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                canvas.DrawLine(X(a.Day), Position(a), X(b.Day), Position(b));
            }
            canvas.StrokeDashPattern = null;
            foreach (var point in points)
            {
                float x = X(point.Day), y = Position(point);
                bool selected = point.Day == Selected;
                float radius = mini ? 1.7f : selected ? 5 : points.Length > 30 ? 1.7f : 3.5f;
                canvas.FillColor = color;
                canvas.FillCircle(x, y, radius);
                if (!selected && !mini && radius > 2)
                {
                    canvas.FillColor = Tone("CardSurface");
                    canvas.FillCircle(x, y, radius - 1.6f);
                }
            }
        }
    }
}

public sealed class BiometricChart : GraphicsView
{
    internal event Action<DateOnly>? Chosen;
    private float startX, startY;
    private bool tracking, horizontal;

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler?.PlatformView is NativeView view) view.Touch += Touch;
    }

    protected override void OnHandlerChanging(HandlerChangingEventArgs args)
    {
        if (args.OldHandler?.PlatformView is NativeView view) view.Touch -= Touch;
        base.OnHandlerChanging(args);
    }

    private void Touch(object? sender, NativeView.TouchEventArgs args)
    {
        if (sender is not NativeView view || args.Event is not MotionEvent motion ||
            Drawable is not BiometricPlot plot) return;
        float density = view.Resources?.DisplayMetrics?.Density ?? 1;
        float x = motion.GetX() / density, y = motion.GetY() / density;
        if (motion.ActionMasked == MotionEventActions.Down)
        {
            startX = x;
            startY = y;
            horizontal = false;
            tracking = true;
            view.Parent?.RequestDisallowInterceptTouchEvent(true);
        }
        args.Handled = tracking;
        if (!tracking) return;
        switch (motion.ActionMasked)
        {
            case MotionEventActions.Move:
                if (!horizontal && Math.Abs(y - startY) > Math.Max(6, Math.Abs(x - startX))) Release();
                else if (Math.Abs(x - startX) > 5 || horizontal)
                {
                    horizontal = true;
                    if (plot.At(x) is DateOnly date) Chosen?.Invoke(date);
                }
                break;
            case MotionEventActions.Up:
                if (plot.At(x) is DateOnly day) Chosen?.Invoke(day);
                Release();
                break;
            case MotionEventActions.Cancel:
            case MotionEventActions.PointerDown:
                Release();
                break;
        }

        void Release()
        {
            tracking = false;
            view.Parent?.RequestDisallowInterceptTouchEvent(false);
        }
    }
}
