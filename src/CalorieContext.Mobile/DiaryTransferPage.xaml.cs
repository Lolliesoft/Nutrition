using Android.Content;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;
using System.Security.Cryptography;

namespace CalorieContext.Mobile;

public partial class DiaryTransferPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly>? selectDay;
    private readonly DateOnly day;
    private readonly AndroidSharedDiaryFolder? sharedFolder;
    private bool busy;
    private bool opening;

    internal DiaryTransferPage(DiaryStore diary, DateOnly selectedDay, Action<DateOnly>? selectDay = null,
        AndroidSharedDiaryFolder? sharedFolder = null)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        this.sharedFolder = sharedFolder;
        day = selectedDay;
        InitializeComponent();
        if (Encrypted)
        {
            Title = sharedFolder is null ? "Encrypted diary transfer" : "Send diary";
            PassphraseFields.IsVisible = true;
            ImportButton.IsVisible = SharedFolderButton.IsVisible = sharedFolder is null;
            SaveButton.Text = sharedFolder is null ? "Save encrypted diary" : "Send diary";
            Instructions.Text = sharedFolder is null
                ? "Choose dates to export food entries, water totals, and diary notes."
                : $"Choose dates to send food entries, water totals, and diary notes to {sharedFolder.Name}.";
            ExportPassphrase.MaxLength = ConfirmPassphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
            PassphraseHint.Text = EncryptedDiaryFile.PassphraseHint;
        }
        From.Date = ReportRange.EndingOn(selectedDay, 7).Start.ToDateTime(TimeOnly.MinValue);
        Through.Date = selectedDay.ToDateTime(TimeOnly.MinValue);
        UpdateDates();
    }

    private bool Encrypted => selectDay is not null || sharedFolder is not null;
    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    private void DateChanged(object? sender, DateChangedEventArgs e) => UpdateDates();

    private void UpdateDates()
    {
        if (SaveButton is null || From is null || Through is null || busy)
            return;
        bool valid = From.Date is DateTime start && Through.Date is DateTime end && start <= end;
        SaveButton.IsEnabled = valid;
        ShowStatus(valid ? null : "Choose an end date on or after the start date.");
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy || opening || From.Date is not DateTime start || Through.Date is not DateTime end || start > end)
            return;

        string? passphrase = null;
        if (Encrypted)
        {
            passphrase = ExportPassphrase.Text;
            if (!EncryptedDiaryFile.CanProtect(passphrase))
            {
                ShowStatus(EncryptedDiaryFile.PassphraseHint);
                return;
            }
            if (!string.Equals(passphrase, ConfirmPassphrase.Text, StringComparison.Ordinal))
            {
                ShowStatus("The two passphrases must match.");
                return;
            }
            ExportPassphrase.Text = ConfirmPassphrase.Text = "";
        }

        busy = true;
        DateFields.IsEnabled = PassphraseFields.IsEnabled = SaveButton.IsEnabled = ImportButton.IsEnabled = false;
        SharedFolderButton.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        Progress.IsVisible = Progress.IsRunning = true;
        ShowStatus("Preparing diary file…");
        try
        {
            var file = await Task.Run(() => diary.ReadDiaryTransfer(DateOnly.FromDateTime(start), DateOnly.FromDateTime(end),
                includeDailyDetails: passphrase is not null));
            if (!IsTopPage)
                return;
            if (file.Entries.Length == 0 && file.Water.Length == 0 && file.Notes.Length == 0)
            {
                ShowStatus(Encrypted ? "There are no food entries, water totals, or diary notes in this date range."
                    : "There are no food entries in this date range.");
                return;
            }
            Action<Stream> write = passphrase is null ? file.Write
                : output => EncryptedDiaryFile.Write(output, file, DiaryTransferSource.Android, passphrase);
            if (sharedFolder is not null)
            {
                await Task.Run(() => sharedFolder.Send(write));
                ShowStatus($"Sent {file.DescribeContents()}. " +
                    "On Windows, open the shared diary folder and choose Check for updates.");
                return;
            }
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");

            string name = passphrase is null
                ? FormattableString.Invariant($"CalorieContext-Android-Diary-{file.Start:yyyy-MM-dd}-to-{file.End:yyyy-MM-dd}.json")
                : "CalorieContext-Android" + EncryptedDiaryFile.Extension;
            if (await AndroidFileDocument.SaveAsync(activity, name,
                    passphrase is null ? "application/json" : "application/octet-stream", write))
                ShowStatus($"Saved {file.DescribeContents()}. " +
                    (passphrase is null ? "On your PC, open File → Import Android diary."
                        : "On your PC, open File → Encrypted diary transfer → Import encrypted diary."));
            else
                ShowStatus("Diary export canceled.");
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException
            or ActivityNotFoundException or Java.IO.IOException or Java.Lang.RuntimeException
            or CryptographicException or PlatformNotSupportedException)
        {
            ShowStatus(sharedFolder is null ? "The diary file could not be saved. Try again or choose another folder."
                : "The diary file could not be sent. Check that the shared folder is available and try again.");
        }
        finally
        {
            busy = false;
            DateFields.IsEnabled = PassphraseFields.IsEnabled = SaveButton.IsEnabled = ImportButton.IsEnabled = true;
            SharedFolderButton.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
            Progress.IsRunning = Progress.IsVisible = false;
        }
    }

    private async void SharedFolderClicked(object? sender, EventArgs e)
    {
        if (busy || opening || selectDay is null)
            return;

        opening = true;
        try
        {
            ExportPassphrase.Text = ConfirmPassphrase.Text = "";
            await Navigation.PushAsync(new SharedDiaryFolderPage(diary, day, selectDay));
        }
        finally { opening = false; }
    }

    private async void ImportClicked(object? sender, EventArgs e)
    {
        if (busy || opening || selectDay is null)
            return;

        opening = true;
        try
        {
            ExportPassphrase.Text = ConfirmPassphrase.Text = "";
            await Navigation.PushAsync(new BackupImportPage(diary, selectDay, encryptedDiary: true));
        }
        finally { opening = false; }
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message ?? "";
        Status.IsVisible = message is not null;
        if (message is not null && IsTopPage)
            SemanticScreenReader.Default.Announce(message);
    }
}
