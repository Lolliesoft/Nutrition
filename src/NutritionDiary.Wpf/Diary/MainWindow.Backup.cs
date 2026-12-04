using System.Windows;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private void BackupRestore_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        var dialog = new BackupRestoreWindow(this, S.LocalPath);
        if (dialog.ShowDialog() != true || dialog.RestoreSelection is not { } backup) return;

        ((App)Application.Current).BackupToRestore = backup;
        Application.Current.Shutdown();
    });
}
