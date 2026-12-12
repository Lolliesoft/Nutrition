using System.IO;
using System.Text.Json;
using System.Windows;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal partial class SharedDiaryFolderWindow : Window
{
    private readonly AndroidDiaryImport transfer;
    private readonly Action<AndroidDiaryImportResult> applyResult;
    private readonly string settingsFile;
    private readonly SharedDiaryNotice initialNotice;
    private FolderSettings? settings;
    private DateOnly selectedDay;
    private bool busy;

    internal SharedDiaryFolderWindow(Window owner, AndroidDiaryImport transfer, DateOnly selectedDay, string settingsFile,
        Action<AndroidDiaryImportResult> applyResult, SharedDiaryNotice initialNotice = SharedDiaryNotice.None)
    {
        this.transfer = transfer;
        this.selectedDay = selectedDay;
        this.settingsFile = settingsFile;
        this.applyResult = applyResult;
        this.initialNotice = initialNotice;
        InitializeComponent();
        Owner = owner;
        settings = LoadSettings(settingsFile);
        Refresh();
        Loaded += CheckSavedFolder;
    }

    private async void CheckSavedFolder(object sender, RoutedEventArgs e)
    {
        Loaded -= CheckSavedFolder;
        if (initialNotice == SharedDiaryNotice.UpdateAvailable)
        {
            await CheckAsync();
            return;
        }
        if (initialNotice == SharedDiaryNotice.ReconnectFolder)
        {
            ShowReconnectFolder();
            await Task.Yield();
            if (IsVisible)
                await ChooseAsync();
            return;
        }
        if (settings is not { } saved)
            return;
        await CheckFolderAvailability(saved.Path);
    }

    private async void Choose_Click(object sender, RoutedEventArgs e) => await ChooseAsync();

    private async Task ChooseAsync()
    {
        if (busy) return;
        var picker = new OpenFolderDialog { Title = "Choose shared diary folder" };
        if (picker.ShowDialog(this) != true) return;
        string folder = picker.FolderName;
        if (!await CheckFolderAvailability(folder) || !IsVisible) return;
        ChooseButton.Content = "_Choose folder…";
        if (!string.Equals(settings?.Path, folder, StringComparison.OrdinalIgnoreCase))
            SaveState(new(folder), "Shared folder selected.", "The shared folder could not be remembered. Choose it again to retry.");
        else
            Status.Text = "Shared folder selected.";
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (busy || settings is not { } saved) return;
        if (!await CheckFolderAvailability(saved.Path) || !IsVisible) return;
        var export = new EncryptedDiaryExportWindow(this, transfer, selectedDay, saved.Path);
        if (export.ShowDialog() != true) return;
        SaveState(saved with { LastSent = DateTimeOffset.UtcNow },
            $"Sent {export.SavedContents}. Check for updates on Android.",
            "Diary sent. The time could not be saved.");
    }

    private async void Check_Click(object sender, RoutedEventArgs e) => await CheckAsync();

    private async Task CheckAsync()
    {
        if (busy || settings is not { } saved) return;
        SetBusy(true);
        Status.Text = "Checking the shared folder…";
        (string Path, EncryptedDiaryFile.LockedDiary File, bool Reviewed)? latest;
        try
        {
            latest = await Task.Run<(string, EncryptedDiaryFile.LockedDiary, bool)?>(() =>
            {
                string? path = FindAndroidDiary(saved.Path);
                if (path is null)
                    return null;
                using var stream = File.OpenRead(path);
                var file = EncryptedDiaryFile.ReadLocked(stream);
                return (path, file, transfer.HasReviewedSharedFile(file.Fingerprint));
            });
        }
        catch (InvalidDataException error)
        {
            if (IsVisible) Status.Text = error.Message;
            return;
        }
        catch (SqliteException)
        {
            if (IsVisible) Status.Text = "The diary could not be checked. Try again.";
            return;
        }
        catch (FileNotFoundException)
        {
            if (IsVisible) Status.Text = "The diary file changed during the check. Check for updates again.";
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (IsVisible) ShowReconnectFolder();
            return;
        }
        finally { SetBusy(false); }
        if (!IsVisible) return;
        if (latest is not { } selected)
        {
            Status.Text = "There is no diary file from Android in this folder yet.";
            return;
        }
        if (selected.Reviewed)
        {
            Status.Text = "You’re up to date. This diary file has already been reviewed.";
            return;
        }

        Status.Text = "";
        var import = new AndroidDiaryImportWindow(this, transfer, selected.Path, encrypted: true, sharedFile: selected.File);
        if (import.ShowDialog() != true) return;
        var result = import.Result;
        if (result.LatestDiaryDay is DateOnly latestDay)
            selectedDay = latestDay;
        applyResult(result);
        SaveState(saved with { LastImported = DateTimeOffset.UtcNow }, "Diary review applied.",
            "Diary review applied. The time could not be saved.");
    }

    private async Task<bool> CheckFolderAvailability(string folder)
    {
        SetBusy(true);
        Status.Text = "Checking the shared folder…";
        try
        {
            bool available = await Task.Run(() => Directory.Exists(folder));
            if (IsVisible)
            {
                if (available)
                    Status.Text = "";
                else
                    ShowReconnectFolder();
            }
            return available;
        }
        finally { SetBusy(false); }
    }

    internal static SharedDiaryNotice CheckForUpdate(string settingsFile, AndroidDiaryImport transfer, CancellationToken token)
    {
        if (LoadSettings(settingsFile) is not { } saved)
            return SharedDiaryNotice.None;

        try
        {
            string? path = FindAndroidDiary(saved.Path, token);
            if (path is null)
                return SharedDiaryNotice.None;
            try
            {
                using var stream = File.OpenRead(path);
                string fingerprint = EncryptedDiaryFile.ReadFingerprint(stream, token);
                return transfer.HasReviewedSharedFile(fingerprint) ? SharedDiaryNotice.None : SharedDiaryNotice.UpdateAvailable;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or SqliteException)
            {
                return SharedDiaryNotice.TryAgain;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return SharedDiaryNotice.ReconnectFolder;
        }
    }

    private static string? FindAndroidDiary(string folder, CancellationToken token = default) =>
        SharedDiaryExchange.FindLatest(Directory.EnumerateFiles(folder), Path.GetFileName, DiaryTransferSource.Android, token);

    private static FolderSettings? LoadSettings(string settingsFile)
    {
        try
        {
            using var input = File.OpenRead(settingsFile);
            var saved = JsonSerializer.Deserialize<FolderSettings>(input);
            return saved is { Path.Length: > 0 } && Path.IsPathFullyQualified(saved.Path) ? saved : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void SaveState(FolderSettings next, string success, string failed)
    {
        settings = next;
        Refresh();
        try
        {
            ReportExport.SaveFile(settingsFile, file => JsonSerializer.Serialize(file, next));
            Status.Text = success;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status.Text = failed;
        }
    }

    private void Refresh()
    {
        FolderName.Text = settings?.Path ?? "No folder selected";
        LastSent.Text = FormatTime(settings?.LastSent);
        LastImported.Text = FormatTime(settings?.LastImported);
        SetBusy(busy);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        ChooseButton.IsEnabled = !value;
        SendButton.IsEnabled = CheckButton.IsEnabled = !value && settings is not null;
    }

    private void ShowReconnectFolder()
    {
        ChooseButton.Content = "_" + SharedDiaryUpdateCheck.ReconnectLabel + "…";
        Status.Text = SharedDiaryUpdateCheck.FolderUnavailable;
    }

    private static string FormatTime(DateTimeOffset? time) => time?.ToLocalTime().ToString("g") ?? "—";

    private sealed record FolderSettings(string Path, DateTimeOffset? LastSent = null, DateTimeOffset? LastImported = null);
}
