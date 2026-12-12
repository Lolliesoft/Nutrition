using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal partial class EncryptedDiaryExportWindow : Window
{
    private readonly AndroidDiaryImport transfer;
    private readonly string? sharedFolder;
    private bool busy;

    internal EncryptedDiaryExportWindow(Window owner, AndroidDiaryImport transfer, DateOnly selectedDay, string? sharedFolder = null)
    {
        this.transfer = transfer;
        this.sharedFolder = sharedFolder;
        InitializeComponent();
        Owner = owner;
        if (sharedFolder is not null)
        {
            Title = "CalorieContext — Send diary";
            Heading.Text = "Send diary";
            Instructions.Text = "Choose dates to send food entries, water totals, and diary notes to the shared folder.";
            SaveButton.Content = "_Send diary";
        }
        From.SelectedDate = ReportRange.EndingOn(selectedDay, 7).Start.ToDateTime(TimeOnly.MinValue);
        Through.SelectedDate = selectedDay.ToDateTime(TimeOnly.MinValue);
        Passphrase.MaxLength = ConfirmPassphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
        PassphraseHint.Text = EncryptedDiaryFile.PassphraseHint;
    }

    internal string? SavedContents { get; private set; }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (From.SelectedDate is not DateTime first || Through.SelectedDate is not DateTime last || first > last)
        {
            Status.Text = "Choose an end date on or after the start date.";
            return;
        }
        string passphrase = Passphrase.Password;
        if (!EncryptedDiaryFile.CanProtect(passphrase))
        {
            Status.Text = EncryptedDiaryFile.PassphraseHint;
            Passphrase.Focus();
            return;
        }
        if (!string.Equals(passphrase, ConfirmPassphrase.Password, StringComparison.Ordinal))
        {
            Status.Text = "The two passphrases must match.";
            ConfirmPassphrase.Focus();
            return;
        }
        string? fileName = null;
        if (sharedFolder is null)
        {
            var picker = new SaveFileDialog
            {
                Title = "Save encrypted diary", Filter = "CalorieContext encrypted diary (*.ccdiary)|*.ccdiary",
                FileName = "CalorieContext-Windows" + EncryptedDiaryFile.Extension, DefaultExt = EncryptedDiaryFile.Extension
            };
            if (picker.ShowDialog(this) != true) return;
            fileName = picker.FileName;
        }

        Passphrase.Clear();
        ConfirmPassphrase.Clear();
        SetBusy(true);
        Status.Text = "Preparing encrypted diary…";
        try
        {
            SavedContents = await Task.Run(() =>
            {
                var diary = transfer.ReadForExport(DateOnly.FromDateTime(first), DateOnly.FromDateTime(last));
                if (diary.Entries.Length == 0 && diary.Water.Length == 0 && diary.Notes.Length == 0)
                    return null;
                string destination = fileName ?? Path.Combine(sharedFolder!,
                    SharedDiaryExchange.CreateFileName(DiaryTransferSource.Windows, DateTimeOffset.UtcNow));
                ReportExport.SaveFile(destination, stream =>
                    EncryptedDiaryFile.Write(stream, diary, DiaryTransferSource.Windows, passphrase));
                return diary.DescribeContents();
            });
            if (SavedContents is null)
                Status.Text = "There are no food entries, water totals, or diary notes in this date range.";
        }
        catch (InvalidDataException error)
        {
            Status.Text = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException
            or CryptographicException or PlatformNotSupportedException or FormatException)
        {
            Status.Text = sharedFolder is null ? "The encrypted diary file could not be saved. Try again or choose another folder."
                : "The diary file could not be sent. Check that the shared folder is available and try again.";
        }
        finally { SetBusy(false); }
        if (SavedContents is not null) DialogResult = true;
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Fields.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = !value;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (busy) e.Cancel = true;
        if (!e.Cancel)
        {
            Passphrase.Clear();
            ConfirmPassphrase.Clear();
        }
    }
}
