using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static CalorieContext.Mobile.AndroidSharedDiaryFolder;

namespace CalorieContext.Mobile;

public partial class SharedDiaryFolderPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> selectDay;
    private DateOnly day;
    private AndroidSharedDiaryFolder? folder;
    private SharedDiaryNotice initialNotice;
    private bool busy;

    internal SharedDiaryFolderPage(DiaryStore diary, DateOnly day, Action<DateOnly> selectDay,
        SharedDiaryNotice initialNotice = SharedDiaryNotice.None)
    {
        this.diary = diary;
        this.day = day;
        this.selectDay = selectDay;
        this.initialNotice = initialNotice;
        InitializeComponent();
        Refresh();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Refresh();
        if (initialNotice == SharedDiaryNotice.None && PremiumAccess.Allows(PremiumFeature.Transfer))
            await CheckAsync();
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    internal async Task OpenNoticeAsync()
    {
        var notice = initialNotice;
        initialNotice = SharedDiaryNotice.None;
        if (notice == SharedDiaryNotice.UpdateAvailable)
            await CheckAsync();
        else if (notice == SharedDiaryNotice.ReconnectFolder)
        {
            ChooseFolder.Text = SharedDiaryUpdateCheck.ReconnectLabel;
            ShowStatus(SharedDiaryUpdateCheck.FolderUnavailable);
            await ChooseAsync();
        }
    }

    private async void ChooseClicked(object? sender, EventArgs e) => await ChooseAsync();

    private async Task ChooseAsync()
    {
        if (busy || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;
        SetBusy(true);
        try
        {
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("The Android folder picker is unavailable.");
            if (await activity.PickDiaryFolderAsync() is not { } selection)
                return;
            using var uri = selection.Uri;
            if (!PremiumAccess.Allows(PremiumFeature.Transfer)) return;
            await Task.Run(() => AndroidSharedDiaryFolder.Connect(uri, selection.Flags));
            Inbox.ItemsSource = null;
            Refresh();
            ChooseFolder.Text = "Choose folder";
        }
        catch (Exception error) when (IsFolderError(error))
        {
            ShowStatus(FolderError(error));
            return;
        }
        finally { SetBusy(false); }
        await CheckAsync();
    }

    private async void SendClicked(object? sender, EventArgs e)
    {
        if (busy || folder is not { } current || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;
        SetBusy(true);
        try
        {
            await Task.Run(current.CheckFolder);
            await Navigation.PushAsync(new DiaryTransferPage(diary, day, sharedFolder: current));
        }
        catch (Exception error) when (IsFolderError(error))
        {
            ShowStatus(FolderError(error));
        }
        finally { SetBusy(false); }
    }

    private async void CheckClicked(object? sender, EventArgs e) => await CheckAsync();

    private async Task CheckAsync()
    {
        if (busy || folder is not { } current || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;
        SetBusy(true);
        ShowStatus("Checking the shared folder…");
        try
        {
            var inbox = await Task.Run(() => current.ReadInbox(diary.ReadReviewedSharedFiles()));
            Inbox.ItemsSource = inbox.Pending;
            ChooseFolder.Text = "Choose folder";
            ShowStatus(inbox.StatusText);
        }
        catch (SqliteException)
        {
            ShowStatus("The diary could not be checked. Try again.");
        }
        catch (Exception error) when (IsFolderError(error))
        {
            Inbox.ItemsSource = null;
            ChooseFolder.Text = SharedDiaryUpdateCheck.ReconnectLabel;
            ShowStatus(FolderError(error));
        }
        finally { SetBusy(false); }
    }

    private async void ReviewClicked(object? sender, EventArgs e)
    {
        if (busy || folder is not { } current || sender is not Button { CommandParameter: SharedDiaryInboxItem item } ||
            !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;
        SetBusy(true);
        ShowStatus("Opening the selected diary file…");
        bool refresh = false;
        try
        {
            var file = await Task.Run(() => diary.HasReviewedSharedFile(item.Fingerprint) ? null : current.OpenWindowsDiary(item));
            if (file is null)
                refresh = true;
            else
                await Navigation.PushAsync(new BackupImportPage(diary, SelectImportedDay, sharedDocument: file));
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (IsFolderError(error) || error is SqliteException)
        {
            ShowStatus("The selected diary file could not be opened. Check for updates and try again.");
        }
        finally { SetBusy(false); }
        if (refresh)
            await CheckAsync();
    }

    private void SelectImportedDay(DateOnly selected)
    {
        day = selected;
        selectDay(selected);
    }

    private void Refresh()
    {
        folder = AndroidSharedDiaryFolder.Load();
        FolderName.Text = folder?.Name ?? "No folder selected";
        LastSent.Text = FormatTime(folder?.LastSent);
        LastImported.Text = FormatTime(folder?.LastImported);
        SetBusy(busy);
    }

    private static string FormatTime(DateTime? time) => time is { } date && date != DateTime.MinValue
        ? date.ToLocalTime().ToString("g") : "—";

    private void SetBusy(bool value)
    {
        busy = value;
        Progress.IsVisible = Progress.IsRunning = value;
        ChooseFolder.IsEnabled = !value;
        SendDiary.IsEnabled = CheckUpdates.IsEnabled = !value && folder is not null;
        NavigationPage.SetHasBackButton(this, !value);
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message ?? "";
        Status.IsVisible = message is not null;
        if (message is not null && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            SemanticScreenReader.Default.Announce(message);
    }

    private static string FolderError(Exception error) => error is IOException
        ? error.Message : SharedDiaryUpdateCheck.FolderUnavailable;
}
