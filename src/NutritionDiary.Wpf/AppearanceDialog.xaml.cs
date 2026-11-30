using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed partial class AppearanceDialog : Window
{
    private readonly AppearanceManager appearance;

    internal AppearanceDialog(Window owner, AppearanceManager appearance)
    {
        this.appearance = appearance;
        InitializeComponent();
        Owner = owner;
        ModeSelector.ItemsSource = Enum.GetValues<AppearanceMode>();
        SkinSelector.ItemsSource = Enum.GetValues<AppearanceSkin>();
        ModeSelector.SelectedItem = appearance.Saved.Mode;
        SkinSelector.SelectedItem = appearance.Saved.Skin;
        ModeSelector.SelectionChanged += SelectionChanged;
        SkinSelector.SelectionChanged += SelectionChanged;
    }

    private AppearanceOptions? Selection => ModeSelector.SelectedItem is AppearanceMode mode
        && SkinSelector.SelectedItem is AppearanceSkin skin ? new(mode, skin) : null;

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
            SaveError.Text = $"Could not save appearance settings. {error.Message}";
            SaveError.Visibility = Visibility.Visible;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DialogResult != true)
            appearance.Preview(appearance.Saved);
        base.OnClosed(e);
    }
}
