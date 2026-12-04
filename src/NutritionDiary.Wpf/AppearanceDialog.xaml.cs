using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed partial class AppearanceDialog : Window
{
    private readonly AppearanceManager appearance;
    private readonly ThemeChoice[] themes = Enum.GetValues<AppearanceSkin>().Select(skin => new ThemeChoice(skin)).ToArray();
    private bool? darkSwatches;

    internal AppearanceDialog(Window owner, AppearanceManager appearance)
    {
        this.appearance = appearance;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;

        ModeSelector.ItemsSource = Enum.GetValues<AppearanceMode>();
        SkinSelector.ItemsSource = themes;
        ModeSelector.SelectedItem = appearance.Saved.Mode;
        SkinSelector.SelectedItem = themes.FirstOrDefault(theme => theme.Skin == appearance.Saved.Skin) ?? themes[0];
        RefreshSwatches();
        appearance.PaletteChanged += PaletteChanged;
        ModeSelector.SelectionChanged += SelectionChanged;
        SkinSelector.SelectionChanged += SelectionChanged;
    }

    private AppearanceOptions? Selection => ModeSelector.SelectedItem is AppearanceMode mode
        && SkinSelector.SelectedItem is ThemeChoice theme ? appearance.Saved with { Mode = mode, Skin = theme.Skin } : null;

    private void PaletteChanged(object? sender, EventArgs e) => RefreshSwatches();

    private void RefreshSwatches()
    {
        bool contrast = appearance.UsesWindowsContrast;
        bool dark = appearance.IsDark;
        WindowsContrastNote.Visibility = contrast ? Visibility.Visible : Visibility.Collapsed;
        if (!contrast && darkSwatches == dark) return;

        foreach (var theme in themes)
            theme.UpdateSwatches(dark, contrast);
        darkSwatches = contrast ? null : dark;
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selection is AppearanceOptions options)
            appearance.Preview(options);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Selection is not AppearanceOptions options)
            return;

        try
        {
            appearance.Save(options);
            DialogResult = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SaveError.Visibility = Visibility.Visible;
            SaveError.Text = $"Could not save appearance settings. {error.Message}";
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        appearance.PaletteChanged -= PaletteChanged;
        if (DialogResult != true)
            appearance.Preview(appearance.Saved);
        base.OnClosed(e);
    }

    private sealed class ThemeChoice(AppearanceSkin skin) : INotifyPropertyChanged
    {
        public AppearanceSkin Skin { get; } = skin;
        public string Name => Skin switch
        {
            AppearanceSkin.CyberYellow => "Cyber Yellow",
            AppearanceSkin.NeonSynth => "Neon Synth",
            _ => Skin.ToString()
        };
        public AppearanceSwatches? Swatches { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void UpdateSwatches(bool dark, bool contrast)
        {
            Swatches = AppearancePalette.Preview(Skin, dark, contrast);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Swatches)));
        }
    }
}
