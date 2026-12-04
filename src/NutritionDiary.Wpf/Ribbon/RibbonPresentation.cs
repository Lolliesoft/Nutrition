using System.Windows;
using System.Windows.Media;

namespace NutritionDiary.Wpf;

internal enum RibbonLayout { Classic, Simplified }
internal enum RibbonDisplay { Always, TabsOnly, AutoHide }

public static class RibbonPresentation
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph", typeof(Geometry), typeof(RibbonPresentation));

    public static Geometry? GetGlyph(DependencyObject element) => (Geometry?)element.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject element, Geometry value) => element.SetValue(GlyphProperty, value);

    public static readonly DependencyProperty CompactProperty = DependencyProperty.RegisterAttached(
        "Compact", typeof(bool), typeof(RibbonPresentation), new PropertyMetadata(false));

    public static bool GetCompact(DependencyObject element) => (bool)element.GetValue(CompactProperty);
    public static void SetCompact(DependencyObject element, bool value) => element.SetValue(CompactProperty, value);
}
