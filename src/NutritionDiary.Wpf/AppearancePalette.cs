using System.Windows;
using System.Windows.Media;

namespace NutritionDiary.Wpf;

internal static class AppearancePalette
{
    internal static ResourceDictionary Create(bool dark, AppearanceSkin skin, bool highContrast)
    {
        (uint Accent, uint Ribbon, uint Heading, uint Detail) colors = (skin, dark) switch
        {
            (AppearanceSkin.Ocean, false) => (0x265DACu, 0xE5EDF9u, 0xD9E7F9u, 0xEEF4FCu),
            (AppearanceSkin.Ocean, true) => (0x9CC7FFu, 0x202F45u, 0x2A3B54u, 0x24354Au),
            (AppearanceSkin.Plum, false) => (0x794690u, 0xF1E9F5u, 0xEBDDF3u, 0xF5EDF8u),
            (AppearanceSkin.Plum, true) => (0xD5B6F6u, 0x33283Eu, 0x40324Du, 0x3A2B46u),
            (_, true) => (0x70D5C4u, 0x20313Bu, 0x2A404Cu, 0x223936u),
            _ => (0x176E65u, 0xE7EEF4u, 0xDDEAF4u, 0xF0F6F5u)
        };

        var resources = new ResourceDictionary();
        var window = SystemColors.WindowBrush;
        var text = SystemColors.WindowTextBrush;
        var highlight = SystemColors.HighlightBrush;

        void Add(string key, uint light, uint darkColor, Brush contrastBrush)
        {
            resources[key] = highContrast ? contrastBrush : BrushFrom(dark ? darkColor : light);
        }

        Add("WindowBackground", 0xF1F5F7, 0x141D25, window);
        Add("Surface", 0xFFFFFF, 0x1D2832, window);
        Add("AlternateSurface", 0xF6F9FA, 0x222E38, window);
        Add("BorderLine", 0xC7D7E3, 0x425868, text);
        Add("Ink", 0x183047, 0xE6EFF3, text);
        Add("MutedText", 0x486276, 0xAEC1CD, text);
        Add("PositiveText", 0x26794F, 0x8ADCAB, text);
        Add("InfoText", 0x2766AD, 0xA1C9FF, text);
        Add("WarningText", 0x835414, 0xF2C385, text);
        Add("DangerText", 0xA52D35, 0xFFADB5, text);
        Add("FavoriteText", 0x845C10, 0xF3CD72, text);
        Add("ActivityBackground", 0xEDF5E9, 0x273B30, window);
        Add("ProgressTrack", 0xCEDAE2, 0x40515F, window);

        Add("Accent", colors.Accent, colors.Accent, highlight);
        Add("OnAccent", 0xFFFFFF, 0x14202C, SystemColors.HighlightTextBrush);
        Add("RibbonBackground", colors.Ribbon, colors.Ribbon, window);
        Add("HeadingBackground", colors.Heading, colors.Heading, window);
        Add("DetailBackground", colors.Detail, colors.Detail, window);
        Add("FocusBorder", colors.Accent, colors.Accent, highlight);

        Add("NutritionFactsInk", 0x111111, 0xF2F3F6, text);
        Add("NutritionFactsRule", 0x776F69, 0x91877F, text);
        Add("NutritionFactsServing", 0xD9EFFB, 0x263D4B, window);
        Add("NutritionFactsCalories", 0xF7C6DC, 0x493041, window);
        Add("NutritionFactsAmounts", 0xFDE8BE, 0x372F23, window);
        Add("NutritionFactsDailyValue", 0xE7D9EC, 0x3E334B, window);
        Add("NutritionFactsNotes", 0xDCDDDF, 0x34373B, window);

        uint endpoint = dark ? 0xFFFFFFu : 0u;
        resources["AccentHover"] = highContrast ? highlight : Mix(colors.Accent, endpoint, 0.10);
        resources["AccentPressed"] = highContrast ? highlight : Mix(colors.Accent, endpoint, 0.20);
        resources["RibbonHover"] = highContrast ? window : Mix(colors.Ribbon, colors.Accent, 0.10);
        resources["RibbonSelected"] = highContrast ? window : Mix(colors.Ribbon, colors.Accent, 0.20);
        resources["RibbonPressed"] = highContrast ? window : Mix(colors.Ribbon, colors.Accent, 0.30);
        resources["DropHighlight"] = highContrast ? window : Mix(dark ? 0x1D2832u : 0xFFFFFFu, colors.Accent, 0.22);
        return resources;
    }

    private static SolidColorBrush BrushFrom(uint rgb) => BrushFrom(ToColor(rgb));

    private static Color ToColor(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static SolidColorBrush BrushFrom(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Mix(uint background, uint accent, double amount)
    {
        var start = ToColor(background);
        var end = ToColor(accent);
        byte Channel(byte from, byte to) => (byte)Math.Round(from + (to - from) * amount);
        return BrushFrom(Color.FromRgb(Channel(start.R, end.R), Channel(start.G, end.G), Channel(start.B, end.B)));
    }
}
