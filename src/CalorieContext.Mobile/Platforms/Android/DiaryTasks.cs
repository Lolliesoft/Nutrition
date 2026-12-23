using Android.App;
using Android.Content;
using Android.Content.PM;

namespace CalorieContext.Mobile;

// The home-screen aliases target a no-history trampoline. Some Recents implementations
// instead read the icon of the real task root. Give that root the same adaptive resource,
// without enabling another launcher entry or disabling a running diary activity.
internal static class DiaryTasks
{
    internal const ConfigChanges Changes = ConfigChanges.Density | ConfigChanges.Orientation |
        ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.ScreenSize | ConfigChanges.UiMode;

    internal static (Type Root, int Icon) For(BrandPalette palette) => palette.Key switch
    {
        "dark_plum" => (typeof(DarkPlumActivity), Resource.Drawable.launcher_dark_plum),
        "soft_blush" => (typeof(SoftBlushActivity), Resource.Drawable.launcher_soft_blush),
        "deep_teal" => (typeof(DeepTealActivity), Resource.Drawable.launcher_deep_teal),
        "midnight_blue" => (typeof(MidnightBlueActivity), Resource.Drawable.launcher_midnight_blue),
        "royal_purple" => (typeof(RoyalPurpleActivity), Resource.Drawable.launcher_royal_purple),
        "forest_green" => (typeof(ForestGreenActivity), Resource.Drawable.launcher_forest_green),
        "sage_cream" => (typeof(SageCreamActivity), Resource.Drawable.launcher_sage_cream),
        "charcoal_gold" => (typeof(CharcoalGoldActivity), Resource.Drawable.launcher_charcoal_gold),
        "terracotta" => (typeof(TerracottaActivity), Resource.Drawable.launcher_terracotta),
        "cyber_yellow" => (typeof(CyberYellowActivity), Resource.Drawable.launcher_cyber_yellow),
        "neon_synth" => (typeof(NeonSynthActivity), Resource.Drawable.launcher_neon_synth),
        _ => (typeof(MainActivity), Resource.Drawable.launcher_ocean_blue)
    };
}

[Activity(Name = "com.lolliesoft.caloriecontext.task.DarkPlum", Exported = false,
    Icon = "@drawable/launcher_dark_plum", RoundIcon = "@drawable/launcher_dark_plum",
    Theme = "@style/TaskDarkPlum", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class DarkPlumActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.SoftBlush", Exported = false,
    Icon = "@drawable/launcher_soft_blush", RoundIcon = "@drawable/launcher_soft_blush",
    Theme = "@style/TaskSoftBlush", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class SoftBlushActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.DeepTeal", Exported = false,
    Icon = "@drawable/launcher_deep_teal", RoundIcon = "@drawable/launcher_deep_teal",
    Theme = "@style/TaskDeepTeal", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class DeepTealActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.MidnightBlue", Exported = false,
    Icon = "@drawable/launcher_midnight_blue", RoundIcon = "@drawable/launcher_midnight_blue",
    Theme = "@style/TaskMidnightBlue", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class MidnightBlueActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.RoyalPurple", Exported = false,
    Icon = "@drawable/launcher_royal_purple", RoundIcon = "@drawable/launcher_royal_purple",
    Theme = "@style/TaskRoyalPurple", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class RoyalPurpleActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.ForestGreen", Exported = false,
    Icon = "@drawable/launcher_forest_green", RoundIcon = "@drawable/launcher_forest_green",
    Theme = "@style/TaskForestGreen", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class ForestGreenActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.SageCream", Exported = false,
    Icon = "@drawable/launcher_sage_cream", RoundIcon = "@drawable/launcher_sage_cream",
    Theme = "@style/TaskSageCream", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class SageCreamActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.CharcoalGold", Exported = false,
    Icon = "@drawable/launcher_charcoal_gold", RoundIcon = "@drawable/launcher_charcoal_gold",
    Theme = "@style/TaskCharcoalGold", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class CharcoalGoldActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.Terracotta", Exported = false,
    Icon = "@drawable/launcher_terracotta", RoundIcon = "@drawable/launcher_terracotta",
    Theme = "@style/TaskTerracotta", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class TerracottaActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.CyberYellow", Exported = false,
    Icon = "@drawable/launcher_cyber_yellow", RoundIcon = "@drawable/launcher_cyber_yellow",
    Theme = "@style/TaskCyberYellow", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class CyberYellowActivity : MainActivity { }

[Activity(Name = "com.lolliesoft.caloriecontext.task.NeonSynth", Exported = false,
    Icon = "@drawable/launcher_neon_synth", RoundIcon = "@drawable/launcher_neon_synth",
    Theme = "@style/TaskNeonSynth", LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = DiaryTasks.Changes)]
public sealed class NeonSynthActivity : MainActivity { }
