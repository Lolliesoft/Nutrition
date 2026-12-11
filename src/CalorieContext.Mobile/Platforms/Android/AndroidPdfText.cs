using Android.Text;
using AColor = Android.Graphics.Color;
using APaintFlags = Android.Graphics.PaintFlags;
using ATypeface = Android.Graphics.Typeface;

namespace CalorieContext.Mobile;

internal static class AndroidPdfText
{
    internal static TextPaint Text(float size, AColor color, bool bold = false)
    {
        var paint = new TextPaint(APaintFlags.AntiAlias) { TextSize = size, Color = color };
        paint.SetTypeface(bold ? ATypeface.DefaultBold : ATypeface.Default);
        return paint;
    }

    internal static StaticLayout Layout(string text, int width, TextPaint paint)
    {
        using var value = new Java.Lang.String(text);
        using var builder = StaticLayout.Builder.Obtain(value, 0, text.Length, paint, width);
        builder.SetIncludePad(false);
        return builder.Build();
    }
}
