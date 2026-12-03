using System.Windows;
using System.Windows.Media;

namespace NutritionDiary.Wpf;

internal sealed record AppearanceSwatches(Brush Accent, Brush Ribbon, Brush Heading, Brush Detail);

internal static class AppearancePalette
{
    private readonly record struct Palette(uint Accent, uint Ribbon, uint Heading, uint Detail)
    {
        public uint? Window { get; init; }
        public uint? Surface { get; init; }
        public uint? AlternateSurface { get; init; }
        public uint? Border { get; init; }
        public uint? Ink { get; init; }
        public uint? Muted { get; init; }
        public uint? OnAccent { get; init; }
        public uint? Info { get; init; }
        public uint? Positive { get; init; }
        public uint? Focus { get; init; }
        public uint? RibbonSelected { get; init; }
    }

    private static Palette ColorsFor(AppearanceSkin skin, bool dark) =>
        (skin, dark) switch
        {
            (AppearanceSkin.Ocean, false) => new(0x265DAC, 0xE5EDF9, 0xD9E7F9, 0xEEF4FC),
            (AppearanceSkin.Ocean, true) => new(0x9CC7FF, 0x202F45, 0x2A3B54, 0x24354A),
            (AppearanceSkin.Plum, false) => new(0x794690, 0xF1E9F5, 0xEBDDF3, 0xF5EDF8),
            (AppearanceSkin.Plum, true) => new(0xD5B6F6, 0x33283E, 0x40324D, 0x3A2B46),
            (AppearanceSkin.Evergreen, false) => new(0x206844, 0xE5EFE7, 0xD7E9DD, 0xEAF4ED),
            (AppearanceSkin.Evergreen, true) => new(0x91D3A5, 0x20352A, 0x294635, 0x253C2F),
            (AppearanceSkin.Lagoon, false) => new(0x15677B, 0xE2F0F2, 0xD1E8ED, 0xE9F4F5),
            (AppearanceSkin.Lagoon, true) => new(0x83D6E5, 0x1C343D, 0x254653, 0x233B45),
            (AppearanceSkin.Indigo, false) => new(0x504B9B, 0xEAEAF8, 0xDFDFF4, 0xF0EFFB),
            (AppearanceSkin.Indigo, true) => new(0xB7BAFF, 0x292C45, 0x363A58, 0x2F324D),
            (AppearanceSkin.Rose, false) => new(0x9A3F6A, 0xF6E8EE, 0xF0DBE5, 0xF8EDF2),
            (AppearanceSkin.Rose, true) => new(0xF0A7C5, 0x402D38, 0x563646, 0x47303D),
            (AppearanceSkin.Copper, false) => new(0x935026, 0xF5EBE1, 0xEEDDCB, 0xF8F0E7),
            (AppearanceSkin.Copper, true) => new(0xF0B68C, 0x402E26, 0x52382B, 0x47332B),
            (AppearanceSkin.Amber, false) => new(0x836011, 0xF7EFD9, 0xF0E4C2, 0xFAF4E5),
            (AppearanceSkin.Amber, true) => new(0xF3CE7D, 0x3A3225, 0x514229, 0x44392A),
            (AppearanceSkin.Sandstone, false) => new(0x75604B, 0xF0EBE5, 0xE8E0D5, 0xF6F2EC),
            (AppearanceSkin.Sandstone, true) => new(0xD8C1A9, 0x3A332C, 0x4A4035, 0x403930),
            (AppearanceSkin.Graphite, false) => new(0x4F606D, 0xE9EDF0, 0xDDE3E8, 0xF1F3F5),
            (AppearanceSkin.Graphite, true) => new(0xCBD2DB, 0x292E35, 0x373E46, 0x31373E),
            (AppearanceSkin.Midnight, false) => new(0x23456F, 0xE7ECF6, 0xD7E1F0, 0xEDF1F8),
            (AppearanceSkin.Midnight, true) => new(0xA6CAFC, 0x1B2B43, 0x223854, 0x202F47),
            (AppearanceSkin.CyberYellow, false) => new(0x880425, 0xFFF7C5, 0xF3E600, 0xFFFBE4)
            {
                Window = 0xFFFBEA, Surface = 0xFFFEF5, AlternateSurface = 0xFFF7DA, Border = 0xBD9F54,
                Ink = 0x1A1114, Muted = 0x5C493E, Info = 0x00685F, Focus = 0xC5003C
            },
            (AppearanceSkin.CyberYellow, true) => new(0xF3E600, 0x1C090F, 0x880425, 0x2A0D1B)
            {
                Window = 0x000000, Surface = 0x100B0F, AlternateSurface = 0x1B1319, Border = 0x85465B,
                Ink = 0xFFF5F8, Muted = 0xE1BFCF, OnAccent = 0x000000, Info = 0x55EAD4,
                RibbonSelected = 0xC5003C
            },
            (AppearanceSkin.NeonSynth, false) => new(0x001EFF, 0xEEE8FA, 0xDEDBFF, 0xF2EDFF)
            {
                Window = 0xF3EEFF, Surface = 0xFCFAFF, AlternateSurface = 0xF2ECFA, Border = 0xA28AC9,
                Ink = 0x20143A, Muted = 0x514366, Info = 0x005B77, Focus = 0xBD00FF, RibbonSelected = 0xE4D5FC
            },
            (AppearanceSkin.NeonSynth, true) => new(0x00FFFF, 0x23183F, 0x332254, 0x2B204D)
            {
                Window = 0x21183E, Surface = 0x1C1537, AlternateSurface = 0x281E44, Border = 0x7054A6,
                Ink = 0xF8F4FF, Muted = 0xC5B8E7, OnAccent = 0x100B25, Info = 0x00B8FF,
                Positive = 0x00FF9F, Focus = 0xFF1493, RibbonSelected = 0x43175F
            },
            (_, true) => new(0x70D5C4, 0x20313B, 0x2A404C, 0x223936),
            _ => new(0x176E65, 0xE7EEF4, 0xDDEAF4, 0xF0F6F5)
        };

    internal static AppearanceSwatches Preview(AppearanceSkin skin, bool dark, bool highContrast) =>
        SwatchesFor(ColorsFor(skin, dark), highContrast);

    private static AppearanceSwatches SwatchesFor(Palette colors, bool highContrast)
    {
        if (highContrast)
            return new(SystemColors.HighlightBrush, SystemColors.WindowBrush, SystemColors.WindowBrush, SystemColors.WindowBrush);

        return new(BrushFrom(colors.Accent), BrushFrom(colors.Ribbon), BrushFrom(colors.Heading), BrushFrom(colors.Detail));
    }

    internal static ResourceDictionary Create(bool dark, AppearanceSkin skin, bool highContrast)
    {
        var colors = ColorsFor(skin, dark);
        var swatches = SwatchesFor(colors, highContrast);
        var resources = new ResourceDictionary();
        var window = SystemColors.WindowBrush;
        var text = SystemColors.WindowTextBrush;
        var highlight = SystemColors.HighlightBrush;

        void Add(string key, uint light, uint darkColor, Brush contrastBrush, uint? custom = null)
        {
            resources[key] = highContrast ? contrastBrush : BrushFrom(custom ?? (dark ? darkColor : light));
        }

        Add("WindowBackground", 0xF1F5F7, 0x141D25, window, colors.Window);
        Add("Surface", 0xFFFFFF, 0x1D2832, window, colors.Surface);
        Add("AlternateSurface", 0xF6F9FA, 0x222E38, window, colors.AlternateSurface);
        Add("BorderLine", 0xC7D7E3, 0x425868, text, colors.Border);
        Add("Ink", 0x183047, 0xE6EFF3, text, colors.Ink);
        Add("MutedText", 0x486276, 0xAEC1CD, text, colors.Muted);
        Add("PositiveText", 0x26794F, 0x8ADCAB, text, colors.Positive);
        Add("InfoText", 0x2766AD, 0xA1C9FF, text, colors.Info);
        Add("WarningText", 0x835414, 0xF2C385, text);
        Add("DangerText", 0xA52D35, 0xFFADB5, text);
        Add("FavoriteText", 0x845C10, 0xF3CD72, text);
        Add("ActivityBackground", 0xEDF5E9, 0x273B30, window);
        Add("ProgressTrack", 0xCEDAE2, 0x40515F, window);
        Add("TargetRingTrack", 0xE2E9ED, 0x465765, text);
        resources["TargetRingTrackWidth"] = highContrast ? 2d : 6d;

        resources["Accent"] = swatches.Accent;
        Add("OnAccent", 0xFFFFFF, 0x14202C, SystemColors.HighlightTextBrush, colors.OnAccent);
        resources["RibbonBackground"] = swatches.Ribbon;
        resources["HeadingBackground"] = swatches.Heading;
        resources["DetailBackground"] = swatches.Detail;
        resources["FocusBorder"] = !highContrast && colors.Focus is uint focus ? BrushFrom(focus) : swatches.Accent;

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
        resources["RibbonSelected"] = highContrast ? window :
            colors.RibbonSelected is uint selected ? BrushFrom(selected) : Mix(colors.Ribbon, colors.Accent, 0.20);
        resources["RibbonPressed"] = highContrast ? window : Mix(colors.Ribbon, colors.Accent, 0.30);
        resources["DropHighlight"] = highContrast ? window : Mix(colors.Surface ?? (dark ? 0x1D2832u : 0xFFFFFFu), colors.Accent, 0.22);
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
