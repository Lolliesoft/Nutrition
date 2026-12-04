using System.Windows;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private HelpWindow? helpWindow;

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        if (helpWindow is null)
        {
            helpWindow = new HelpWindow(this);
            helpWindow.Closed += (_, _) => helpWindow = null;
            helpWindow.Show();
        }
        else
        {
            if (helpWindow.WindowState == WindowState.Minimized) helpWindow.WindowState = WindowState.Normal;
            helpWindow.Activate();
        }
    }

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow(this).ShowDialog();

    private void UpdateApplication_Click(object sender, RoutedEventArgs e) =>
        new ApplicationUpdatesWindow(this, App.Updates, App.Version).ShowDialog();
}
