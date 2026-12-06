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
        return BrandPalette.All.FirstOrDefault(palette => ComponentFor(packageName, palette) == component)
            ?? BrandPalette.Default;
    }

    internal static void Select(BrandPalette previous, BrandPalette next)
    {
        var context = Android.App.Application.Context;
        var packages = context.PackageManager ?? throw new InvalidOperationException("Android package manager is unavailable.");
        string packageName = context.PackageName!;
        using var oldIcon = new ComponentName(packageName, ComponentFor(packageName, previous));
        using var newIcon = new ComponentName(packageName, ComponentFor(packageName, next));
        const ComponentEnableOption keepRunning = ComponentEnableOption.DontKillApp;

        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            using var enable = new PackageManager.ComponentEnabledSetting(newIcon, (int)ComponentEnabledState.Enabled, (int)keepRunning);
            using var disable = new PackageManager.ComponentEnabledSetting(oldIcon, (int)ComponentEnabledState.Disabled, (int)keepRunning);
            packages.SetComponentEnabledSettings([enable, disable]);
            return;
        }

        var previousState = packages.GetComponentEnabledSetting(newIcon);
        packages.SetComponentEnabledSetting(newIcon, ComponentEnabledState.Enabled, keepRunning);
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
