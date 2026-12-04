using System.IO;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal enum AppearanceMode { Light, Dark, Windows }
internal enum AppearanceSkin
{
    // Saved appearance settings use this label across app versions.
    [JsonStringEnumMemberName("CalorieSoft")]
    CalorieContext,
    Ocean, Plum, Evergreen, Lagoon, Indigo, Rose, Copper, Amber, Sandstone, Graphite, Midnight,
    CyberYellow, NeonSynth
}

internal sealed record AppearanceOptions(
    AppearanceMode Mode = AppearanceMode.Light,
    AppearanceSkin Skin = AppearanceSkin.CalorieContext,
    RibbonLayout RibbonLayout = RibbonLayout.Classic,
    RibbonDisplay RibbonDisplay = RibbonDisplay.Always);

internal sealed class AppearanceManager : IDisposable
{
    private static readonly JsonSerializerOptions SettingsFormat = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly Application app;
    private readonly string path;
    private AppearanceOptions current;
    private ResourceDictionary? palette;
    private (bool Dark, bool HighContrast, AppearanceSkin Skin)? applied;

    internal AppearanceOptions Saved { get; private set; }
    internal bool IsDark => applied?.Dark == true;
    internal bool UsesWindowsContrast => applied?.HighContrast == true;
    internal event EventHandler? PaletteChanged;

    internal AppearanceManager(Application app, string path)
    {
        this.app = app;
        this.path = path;
        Saved = current = Load();
        Refresh();
        SystemEvents.UserPreferenceChanged += WindowsPreferenceChanged;
        SystemParameters.StaticPropertyChanged += SystemParametersChanged;
    }

    internal void Preview(AppearanceOptions options)
    {
        current = options;
        Refresh();
    }

    internal void Save(AppearanceOptions options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(options, SettingsFormat));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        Saved = options;
        Preview(options);
    }

    private AppearanceOptions Load()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<AppearanceOptions>(File.ReadAllText(path), SettingsFormat) ?? new()
                : new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    private static bool WindowsUsesDarkMode()
    {
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        try
        {
            return (Registry.GetValue(key, "AppsUseLightTheme", null)
                ?? Registry.GetValue(key, "SystemUsesLightTheme", 1)) is 0;
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private void WindowsPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        app.Dispatcher.InvokeAsync(() => Refresh(refreshHighContrastColors: true));
    }

    private void SystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            app.Dispatcher.InvokeAsync(() => Refresh());
    }

    private void Refresh(bool refreshHighContrastColors = false)
    {
        bool highContrast = SystemParameters.HighContrast;
        bool dark = !highContrast && (current.Mode == AppearanceMode.Dark
            || (current.Mode == AppearanceMode.Windows && WindowsUsesDarkMode()));
        var selection = (dark, highContrast, current.Skin);
        if (applied == selection && !(highContrast && refreshHighContrastColors))
            return;

        // WPF supplies templates for standard controls, title bars, and contrast themes.
        // CalorieContext supplies brushes for its own surfaces, icons, and status colors.
        #pragma warning disable WPF0001 // The Fluent theme API is experimental in .NET 10.
        var mode = dark ? ThemeMode.Dark : ThemeMode.Light;
        if (app.ThemeMode != mode)
            app.ThemeMode = mode;
        #pragma warning restore WPF0001

        var next = AppearancePalette.Create(dark, current.Skin, highContrast);
        var dictionaries = app.Resources.MergedDictionaries;
        if (palette is null)
            dictionaries.Add(next);
        else
            dictionaries[dictionaries.IndexOf(palette)] = next;
        palette = next;
        applied = selection;
        PaletteChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= WindowsPreferenceChanged;
        SystemParameters.StaticPropertyChanged -= SystemParametersChanged;
    }
}
