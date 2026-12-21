using Android.Content;
using Android.Content.PM;

namespace CalorieContext.Mobile;

internal static class LauncherIcons
{
    // Keep the original launcher component name for home-screen icons pinned before this update.
    private const string DefaultLauncher = "crc64206274a52335acc2.MainActivity";

    private static string ComponentFor(string packageName, BrandPalette palette) =>
        palette == BrandPalette.Default ? DefaultLauncher : $"{packageName}.launcher.{palette.Key}";

    internal static BrandPalette GetPalette()
    {
        var context = Android.App.Application.Context;
        string packageName = context.PackageName!;
        using var launchIntent = context.PackageManager?.GetLaunchIntentForPackage(packageName);
        string? component = launchIntent?.Component?.ClassName;
        // A user who explicitly returned to Plum before 281 has an Enabled override.
        // Untouched installations use Default, which now opens Ocean Blue.
        if (component == DefaultLauncher && launchIntent?.Component is { } current &&
            context.PackageManager?.GetComponentEnabledSetting(current) == ComponentEnabledState.Enabled)
        {
            var plum = BrandPalette.All.Single(p => p.Key == "dark_plum");
            try { Select(BrandPalette.Default, plum); return plum; }
            catch (Exception error) when (error is Java.Lang.IllegalArgumentException or Java.Lang.SecurityException
                or InvalidOperationException) { return BrandPalette.Default; }
        }
        return BrandPalette.All.FirstOrDefault(palette => ComponentFor(packageName, palette) == component)
            ?? BrandPalette.Default;
    }

    internal static void Select(BrandPalette previous, BrandPalette next)
    {
        var context = Android.App.Application.Context;
        var packages = context.PackageManager ?? throw new InvalidOperationException("Android package manager is unavailable.");
        string packageName = context.PackageName!;
        // A previously selected Ocean Blue has its own alias. Disable that exact
        // component when switching away so an upgrade never leaves two icons.
        using var launch = packages.GetLaunchIntentForPackage(packageName);
        using var oldIcon = new ComponentName(packageName, launch?.Component?.ClassName ?? ComponentFor(packageName, previous));
        using var newIcon = new ComponentName(packageName, ComponentFor(packageName, next));
        var nextState = next == BrandPalette.Default ? ComponentEnabledState.Default : ComponentEnabledState.Enabled;
        const ComponentEnableOption keepRunning = ComponentEnableOption.DontKillApp;

        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            using var enable = new PackageManager.ComponentEnabledSetting(newIcon, (int)nextState, (int)keepRunning);
            using var disable = new PackageManager.ComponentEnabledSetting(oldIcon, (int)ComponentEnabledState.Disabled, (int)keepRunning);
            packages.SetComponentEnabledSettings([enable, disable]);
            return;
        }

        var previousState = packages.GetComponentEnabledSetting(newIcon);
        packages.SetComponentEnabledSetting(newIcon, nextState, keepRunning);
        try
        {
            packages.SetComponentEnabledSetting(oldIcon, ComponentEnabledState.Disabled, keepRunning);
        }
        catch (Exception error) when (error is Java.Lang.IllegalArgumentException or Java.Lang.SecurityException)
        {
            packages.SetComponentEnabledSetting(newIcon, previousState, keepRunning);
            throw;
        }
    }
}
