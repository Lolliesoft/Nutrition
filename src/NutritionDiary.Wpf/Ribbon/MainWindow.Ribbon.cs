using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private RibbonLayout ribbonLayout;
    private RibbonDisplay ribbonDisplay;

    private void InitializeRibbon()
    {
        var preferences = (Application.Current as App)?.Appearance?.Saved ?? new AppearanceOptions();
        ApplyRibbonPreferences(preferences.RibbonLayout, preferences.RibbonDisplay);
    }

    private void ApplyRibbonPreferences(RibbonLayout layout, RibbonDisplay display)
    {
        RibbonFlyout.IsOpen = false;
        ribbonLayout = layout;
        ribbonDisplay = display;
        Resources["CompactRibbon"] = layout == RibbonLayout.Simplified;

        bool pinned = display == RibbonDisplay.Always;
        if (pinned && DockedRibbonHost.Child is null)
        {
            FloatingRibbonHost.Child = null;
            DockedRibbonHost.Child = RibbonCommands;
        }
        else if (!pinned && FloatingRibbonHost.Child is null)
        {
            DockedRibbonHost.Child = null;
            FloatingRibbonHost.Child = RibbonCommands;
        }

        DockedRibbonHost.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRow(RibbonOptionsButton, pinned ? 1 : 0);
        RibbonArea.Margin = new Thickness(0, 0, 0, display == RibbonDisplay.AutoHide ? 0 : 8);
        UpdateRibbonHeader();
    }

    private void UpdateRibbonHeader()
    {
        bool hidden = ribbonDisplay == RibbonDisplay.AutoHide && !RibbonFlyout.IsOpen;
        RibbonHeader.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        RevealRibbonButton.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChangeRibbonPreferences(RibbonLayout layout, RibbonDisplay display)
    {
        ApplyRibbonPreferences(layout, display);
        if ((Application.Current as App)?.Appearance is not { } appearance) return;

        try { appearance.Save(appearance.Saved with { RibbonLayout = layout, RibbonDisplay = display }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status.Text = "The ribbon changed for this session. Your preferences could not be saved.";
        }
    }

    private void RibbonOptions_Click(object sender, RoutedEventArgs e)
    {
        FrameworkElement anchor = sender is MenuItem ? ViewMenu : RibbonOptionsButton;
        if (anchor == ViewMenu) ViewMenu.IsSubmenuOpen = false;

        var menu = (ContextMenu)FindResource("RibbonOptionsMenu");
        foreach (var item in menu.Items.OfType<MenuItem>())
            item.IsChecked = Equals(item.Tag, ribbonLayout.ToString()) || Equals(item.Tag, ribbonDisplay.ToString());

        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.HorizontalOffset = anchor == ViewMenu ? 0 : anchor.ActualWidth - menu.Width;
        menu.IsOpen = true;
    }

    private void RibbonLayout_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse(tag, out RibbonLayout layout))
            ChangeRibbonPreferences(layout, ribbonDisplay);
    }

    private void RibbonDisplay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse(tag, out RibbonDisplay display))
            ChangeRibbonPreferences(ribbonLayout, display);
    }

    private void RibbonTab_Checked(object sender, RoutedEventArgs e)
    {
        if (RibbonCommands is null || sender is not RadioButton { Tag: string tab }) return;
        HomeRibbon.Visibility = tab == "Home" ? Visibility.Visible : Visibility.Collapsed;
        DiaryRibbon.Visibility = tab == "Diary" ? Visibility.Visible : Visibility.Collapsed;
        HealthRibbon.Visibility = tab == "Health" ? Visibility.Visible : Visibility.Collapsed;
        AppRibbon.Visibility = tab == "App" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowRibbonCommands_Click(object sender, RoutedEventArgs e)
    {
        if (ribbonDisplay == RibbonDisplay.Always) return;
        bool restoreKeyboardAccess = sender == RevealRibbonButton && RevealRibbonButton.IsKeyboardFocused;
        RibbonHeader.Visibility = Visibility.Visible;
        RibbonHeader.UpdateLayout();
        RibbonFlyout.IsOpen = true;
        UpdateRibbonHeader();
        if (restoreKeyboardAccess) RibbonOptionsButton.Focus();
    }

    private void RibbonFlyout_Closed(object? sender, EventArgs e) => UpdateRibbonHeader();

    private void RibbonWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!RibbonFlyout.IsOpen) return;
        var origin = e.OriginalSource as DependencyObject;
        var visual = FindAncestor<Visual>(origin);
        if (visual == RibbonArea || visual == FloatingRibbonHost ||
            visual is not null && (RibbonArea.IsAncestorOf(visual) || FloatingRibbonHost.IsAncestorOf(visual))) return;
        if (FindAncestor<ContextMenu>(origin) is { } menu && ReferenceEquals(menu, FindResource("RibbonOptionsMenu"))) return;

        RibbonFlyout.IsOpen = false;
    }

    private void RibbonWindow_Deactivated(object? sender, EventArgs e) => RibbonFlyout.IsOpen = false;

    private void RibbonPreview_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !RibbonFlyout.IsOpen) return;
        RibbonFlyout.IsOpen = false;
        UpdateRibbonHeader();
        if (RevealRibbonButton.IsVisible) RevealRibbonButton.Focus();
        e.Handled = true;
    }
}
