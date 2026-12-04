using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal partial class BackupRestoreWindow : Window
{
    private const string BackupFilter = "CalorieContext backup (*.zip)|*.zip";
    private readonly DiaryBackup backups;
    private bool busy;

    internal BackupRestoreWindow(Window owner, string diaryPath)
    {
        InitializeComponent();
        Owner = owner;
        backups = new DiaryBackup(diaryPath);
    }

    internal DiaryBackup.PreparedBackup? RestoreSelection { get; private set; }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog
        {
            Title = "Save CalorieContext backup",
            FileName = $"CalorieContext-backup-{DateTime.Now:yyyy-MM-dd}.zip",
            Filter = BackupFilter,
            DefaultExt = ".zip"
        };
        if (picker.ShowDialog(this) != true) return;

        SetBusy(true, "Creating a backup of your diary and health records…");
        try
        {
            await Task.Run(() => backups.Create(picker.FileName));
            BackupStatus.Text = $"Backup saved to {picker.FileName}";
        }
        catch (Exception error) when (IsBackupError(error))
        {
            BackupStatus.Text = $"The backup could not be saved. {error.Message}";
        }
        finally { SetBusy(false); }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Open CalorieContext backup", Filter = BackupFilter, CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;

        SetBusy(true, "Checking the backup…");
        DiaryBackup.PreparedBackup? staged = null;
        try
        {
            staged = await Task.Run(() => DiaryBackup.Prepare(picker.FileName));
            SetBusy(false, $"Backup created {staged.CreatedAt.LocalDateTime:g}.");
            var answer = MessageBox.Show(this,
                $"Restore the backup from {staged.CreatedAt.LocalDateTime:g}?\n\n" +
                "This replaces the diary and health records on this PC. CalorieContext will save a recovery backup first, then restart.",
                "Restore backup and restart", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
            if (answer != MessageBoxResult.OK) return;

            RestoreSelection = staged;
            staged = null;
            DialogResult = true;
        }
        catch (Exception error) when (IsBackupError(error))
        {
            BackupStatus.Text = $"The backup could not be opened. {error.Message}";
        }
        finally
        {
            staged?.Dispose();
            SetBusy(false);
        }
    }

    private void SetBusy(bool value, string? status = null)
    {
        busy = value;
        CreateButton.IsEnabled = RestoreButton.IsEnabled = CloseButton.IsEnabled = !value;
        BackupProgress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (status is not null) BackupStatus.Text = status;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (busy) e.Cancel = true;
    }

    private static bool IsBackupError(Exception error) =>
        error is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException or JsonException or ArgumentException;
}
