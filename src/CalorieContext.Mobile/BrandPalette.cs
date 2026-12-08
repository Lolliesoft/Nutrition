namespace CalorieContext.Mobile;

internal sealed record BrandPalette(string Name, string Key, int LogoId, int BackgroundId, int RingId, int PrimaryId,
    bool LightTile = false)
{
    internal static IReadOnlyList<BrandPalette> All { get; } =
    [
        new("Dark Plum", "dark_plum", Resource.Drawable.brand_dark_plum, Resource.Color.brand_dark_plum,
            Resource.Color.brand_dark_plum_ring, Resource.Color.brand_dark_plum_primary),
        new("Soft Blush", "soft_blush", Resource.Drawable.brand_soft_blush, Resource.Color.brand_soft_blush,
            Resource.Color.brand_soft_blush_ring, Resource.Color.brand_soft_blush_primary, LightTile: true),
        new("Deep Teal", "deep_teal", Resource.Drawable.brand_deep_teal, Resource.Color.brand_deep_teal,
            Resource.Color.brand_deep_teal_ring, Resource.Color.brand_deep_teal_primary),
        new("Midnight Blue", "midnight_blue", Resource.Drawable.brand_midnight_blue, Resource.Color.brand_midnight_blue,
            Resource.Color.brand_midnight_blue_ring, Resource.Color.brand_midnight_blue_primary),
        new("Royal Purple", "royal_purple", Resource.Drawable.brand_royal_purple, Resource.Color.brand_royal_purple,
            Resource.Color.brand_royal_purple_ring, Resource.Color.brand_royal_purple_primary),
        new("Forest Green", "forest_green", Resource.Drawable.brand_forest_green, Resource.Color.brand_forest_green,
            Resource.Color.brand_forest_green_ring, Resource.Color.brand_forest_green_primary),
        new("Sage Cream", "sage_cream", Resource.Drawable.brand_sage_cream, Resource.Color.brand_sage_cream,
            Resource.Color.brand_sage_cream_ring, Resource.Color.brand_sage_cream_primary, LightTile: true),
        new("Charcoal Gold", "charcoal_gold", Resource.Drawable.brand_charcoal_gold, Resource.Color.brand_charcoal_gold,
            Resource.Color.brand_charcoal_gold_ring, Resource.Color.brand_charcoal_gold_primary),
        new("Ocean Blue", "ocean_blue", Resource.Drawable.brand_ocean_blue, Resource.Color.brand_ocean_blue,
            Resource.Color.brand_ocean_blue_ring, Resource.Color.brand_ocean_blue_primary),
        new("Terracotta", "terracotta", Resource.Drawable.brand_terracotta, Resource.Color.brand_terracotta,
            Resource.Color.brand_terracotta_ring, Resource.Color.brand_terracotta_primary),
        new("Cyber Yellow", "cyber_yellow", Resource.Drawable.brand_cyber_yellow, Resource.Color.brand_cyber_yellow,
            Resource.Color.brand_cyber_yellow_ring, Resource.Color.brand_cyber_yellow_primary),
        new("Neon Synth", "neon_synth", Resource.Drawable.brand_neon_synth, Resource.Color.brand_neon_synth,
            Resource.Color.brand_neon_synth_ring, Resource.Color.brand_neon_synth_primary)
    ];

    internal static BrandPalette Default => All[0];
    internal string Logo => $"brand_{Key}";

    internal (Color Background, Color Ring, Color Primary) GetColors()
    {
        var context = Android.App.Application.Context;
        return (ToColor(context.GetColor(BackgroundId)), ToColor(context.GetColor(RingId)), ToColor(context.GetColor(PrimaryId)));
    }

    private static Color ToColor(int argb)
    {
        var color = new Android.Graphics.Color(argb);
        return Color.FromRgb(color.R, color.G, color.B);
    }
}
