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
        if (initialNotice == SharedDiaryNotice.ReconnectFolder)
        {
            ShowReconnectFolder();
            await Task.Yield();
            if (IsVisible)
                await ChooseAsync();
            return;
        }
        await CheckAsync();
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
        await CheckAsync(Status.Text);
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

    private async Task CheckAsync(string? precedingStatus = null)
    {
        if (busy || settings is not { } saved) return;
        SetBusy(true);
        Status.Text = "Checking the shared folder…";
        try
        {
            var inbox = await Task.Run(() => ReadInbox(saved.Path, transfer));
            if (!IsVisible) return;
            Inbox.ItemsSource = inbox.Pending;
            Inbox.Visibility = inbox.Pending.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ChooseButton.Content = "_Choose folder…";
            Status.Text = precedingStatus is null ? inbox.StatusText : $"{precedingStatus}\n{inbox.StatusText}";
        }
        catch (SqliteException)
        {
            if (IsVisible) Status.Text = "The diary could not be checked. Try again.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (IsVisible) ShowReconnectFolder();
        }
        finally { SetBusy(false); }
    }

    private async void Review_Click(object sender, RoutedEventArgs e)
    {
        if (busy || settings is not { } saved || sender is not System.Windows.Controls.Button { CommandParameter: SharedDiaryInboxItem item })
            return;
        SetBusy(true);
        Status.Text = "Opening the selected diary file…";
        EncryptedDiaryFile.LockedDiary? file;
        try
        {
            file = await Task.Run(() =>
            {
                if (transfer.HasReviewedSharedFile(item.Fingerprint))
                    return null;
                using var stream = File.OpenRead(item.Location);
                return SharedDiaryExchange.ReadSelected(stream, item);
            });
        }
        catch (InvalidDataException error)
        {
            if (IsVisible) Status.Text = error.Message;
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException)
        {
            if (IsVisible) Status.Text = "The selected diary file could not be opened. Check for updates and try again.";
            return;
        }
        finally { SetBusy(false); }
        if (!IsVisible) return;

        string? reviewStatus = null;
        if (file is not null)
        {
            var import = new AndroidDiaryImportWindow(this, transfer, item.Location, encrypted: true, sharedFile: file);
            if (import.ShowDialog() == true)
            {
                var result = import.Result;
                if (result.LatestDiaryDay is DateOnly latestDay)
                    selectedDay = latestDay;
                applyResult(result);
                SaveState(saved with { LastImported = DateTimeOffset.UtcNow }, "Diary review applied.",
                    "Diary review applied. The time could not be saved.");
                reviewStatus = Status.Text;
            }
        }
        await CheckAsync(reviewStatus);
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

    internal static SharedDiaryCheckResult CheckForUpdates(string settingsFile, AndroidDiaryImport transfer, CancellationToken token)
    {
        if (LoadSettings(settingsFile) is not { } saved)
            return default;

        try
        {
            return ReadInbox(saved.Path, transfer, token).CheckResult;
        }
        catch (SqliteException)
        {
            return new(SharedDiaryNotice.TryAgain);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new(SharedDiaryNotice.ReconnectFolder);
        }
    }

    private static SharedDiaryInbox ReadInbox(string folder, AndroidDiaryImport transfer, CancellationToken token = default) =>
        SharedDiaryExchange.ReadInbox(Directory.EnumerateFiles(folder).Select(path => new SharedDiaryCandidate(path, Path.GetFileName(path))),
            File.OpenRead, DiaryTransferSource.Android, transfer.ReadReviewedSharedFiles(token), token);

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
        Inbox.IsEnabled = !value;
    }

    private void ShowReconnectFolder()
    {
        Inbox.ItemsSource = null;
        Inbox.Visibility = Visibility.Collapsed;
        ChooseButton.Content = "_" + SharedDiaryUpdateCheck.ReconnectLabel + "…";
        Status.Text = SharedDiaryUpdateCheck.FolderUnavailable;
    }

    private static string FormatTime(DateTimeOffset? time) => time?.ToLocalTime().ToString("g") ?? "—";

    private sealed record FolderSettings(string Path, DateTimeOffset? LastSent = null, DateTimeOffset? LastImported = null);
}
