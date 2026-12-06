using System.Globalization;
using Android.Content;
using Android.Provider;
using Microsoft.Data.Sqlite;
using AndroidUri = Android.Net.Uri;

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
            await Task.Run(() => diary.ExportBackup(archive, cache, createdAt.ToUniversalTime()));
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

            ShowStatus("Saving backup…");
            await Task.Run(() => SaveDocument(document, archive));
            ShowStatus("Backup saved.");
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
            ShowStatus(prepared ? "The backup could not be saved. Choose a folder and try again."
                : "The backup could not be prepared. Check available storage and try again.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static void SaveDocument(AndroidUri document, Stream archive)
    {
        var resolver = Android.App.Application.Context.ContentResolver
            ?? throw new IOException("The Android file provider is unavailable.");
        try
        {
            archive.Position = 0;
            using var output = resolver.OpenOutputStream(document, "wt")
                ?? throw new IOException("The selected location could not be opened for writing.");
            archive.CopyTo(output);
            output.Flush();
        }
        catch
        {
            // The create-document picker returns a new file for this export.
            try { DocumentsContract.DeleteDocument(resolver, document); }
            catch (Exception error) when (error is Java.IO.IOException or Java.Lang.RuntimeException
                or IOException or UnauthorizedAccessException) { }
            throw;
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
