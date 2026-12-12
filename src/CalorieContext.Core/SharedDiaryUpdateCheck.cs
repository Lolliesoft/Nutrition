namespace CalorieContext.Core;

public enum SharedDiaryNotice
{
    None,
    UpdateAvailable,
    ReconnectFolder,
    TryAgain
}

public sealed class SharedDiaryUpdateCheck(Func<CancellationToken, SharedDiaryNotice> check, Action<SharedDiaryNotice> show)
{
    public const string UpdateLabel = "Diary update available";
    public const string ReconnectLabel = "Reconnect folder";
    public const string FolderUnavailable = "The shared diary folder is unavailable. Choose the folder again to check for updates.";

    private CancellationTokenSource? running;
    private bool checkAgain;

    // Each diary calls this from its UI thread. A slow provider may keep one read in progress after cancellation.
    public async Task RefreshAsync()
    {
        if (running is not null)
        {
            checkAgain = running.IsCancellationRequested;
            return;
        }

        do
        {
            checkAgain = false;
            using var cancellation = new CancellationTokenSource();
            running = cancellation;
            var token = cancellation.Token;
            try
            {
                var notice = await Task.Run(() => check(token), token);
                if (notice == SharedDiaryNotice.TryAgain)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), token);
                    notice = await Task.Run(() => check(token), token);
                }
                if (!token.IsCancellationRequested)
                    show(notice == SharedDiaryNotice.TryAgain ? SharedDiaryNotice.None : notice);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { running = null; }
        } while (checkAgain);
    }

    public void Cancel()
    {
        checkAgain = false;
        running?.Cancel();
    }
}
