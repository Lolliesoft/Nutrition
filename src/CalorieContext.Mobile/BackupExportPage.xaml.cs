using System.Globalization;
using Android.Content;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BackupExportPage : ContentPage
{
    private readonly DiaryStore diary;
    private bool busy;

    internal BackupExportPage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        SetBusy(true);
        ShowStatus("Preparing backup…");
        bool prepared = false;
        try
        {
            string cache = FileSystem.CacheDirectory;
            string cachePath = Path.Combine(cache, $"android-backup-{Guid.NewGuid():N}.zip");
            var createdAt = DateTimeOffset.Now;
            using var archive = new FileStream(cachePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 65536, options: FileOptions.DeleteOnClose);
            var summary = await Task.Run(() => diary.StageVerifiedBackup(archive, cache, createdAt.ToUniversalTime()));
            prepared = true;
            if (!IsTopPage)
                return;

            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");
            string stamp = createdAt.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
            using var document = await activity.CreateBackupDocumentAsync($"CalorieContext-Android-{stamp}.zip");
            if (document is null)
            {
                ShowStatus("Backup save canceled.");
                return;
            }

            ShowStatus("Saving and checking the backup…");
            await Task.Run(() => AndroidFileDocument.SaveVerified(document, archive));
            string entries = summary.Entries == 1 ? "1 diary entry" : $"{summary.Entries:N0} diary entries";
            string foods = summary.FoodSettings == 1 ? "1 personalized food" : $"{summary.FoodSettings:N0} personalized foods";
            ShowStatus($"Backup saved and verified · {entries} · {foods}");
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (SqliteException)
        {
            ShowStatus("The diary could not be backed up. Try again.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.SecurityException)
        {
            ShowStatus(prepared ? "The backup could not be saved or verified. Choose a local folder and try again."
                : "The backup could not be prepared. Check available storage and try again.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        SaveButton.IsEnabled = !value;
        Progress.IsVisible = value;
        Progress.IsRunning = value;
    }

    private void ShowStatus(string message)
    {
        if (!IsTopPage)
            return;
        Status.Text = message;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
