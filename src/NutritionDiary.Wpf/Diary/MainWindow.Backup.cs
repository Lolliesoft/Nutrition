using System.Windows;
using Microsoft.Win32;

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

    private void ImportAndroidDiary_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (!ready) return;
        var picker = new OpenFileDialog
        {
            Title = "Open Android diary file", Filter = "CalorieContext Android diary (*.json)|*.json", CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return;
        var dialog = new AndroidDiaryImportWindow(this, S.CreateAndroidDiaryImporter(), picker.FileName);
        if (dialog.ShowDialog() != true) return;

        var result = dialog.Result;
        if (result.LatestDiaryDay is DateOnly latest)
        {
            DiaryTabs.SelectedIndex = 0;
            Day.SelectedDate = latest.ToDateTime(TimeOnly.MinValue);
            RefreshDay();
        }
        string summary = result.Added > 0 ? $"Imported {result.Added:N0} Android diary {(result.Added == 1 ? "entry" : "entries")}. " : "";
        if (result.Updated > 0)
            summary += $"Updated {result.Updated:N0} diary {(result.Updated == 1 ? "entry" : "entries")} from Android. ";
        if (result.KeptWindows > 0)
            summary += $"Kept {result.KeptWindows:N0} Windows {(result.KeptWindows == 1 ? "entry" : "entries")}. ";
        if (result.Linked > 0)
            summary += $"Linked {result.Linked:N0} existing {(result.Linked == 1 ? "entry" : "entries")} to Android for future backups. ";
        int otherMatches = result.AlreadyInWindows - result.Linked;
        if (result.Added > 0 || (result.Linked > 0 && otherMatches > 0))
            summary += $"{otherMatches:N0} already in Windows.";
        Status.Text = summary.Length == 0 ? "The selected food entries are already in Windows." : summary.TrimEnd();
    });
}
