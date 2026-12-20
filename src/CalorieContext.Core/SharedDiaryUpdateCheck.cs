namespace CalorieContext.Core;

public enum SharedDiaryNotice
{
    None,
    UpdateAvailable,
    ReconnectFolder,
    TryAgain
}

public readonly record struct SharedDiaryCheckResult(SharedDiaryNotice Notice, int PendingCount = 0);

public sealed class SharedDiaryUpdateCheck(Func<CancellationToken, SharedDiaryCheckResult> check, Action<SharedDiaryCheckResult> show)
{
    public const string ReconnectLabel = "Reconnect folder";
    public const string FolderUnavailable = "The shared diary folder is unavailable. Choose the folder again to check for updates.";

    public static string PendingLabel(int count) => count == 1 ? "1 diary update to review" : $"{count:N0} diary updates to review";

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
                var result = await Task.Run(() => check(token), token);
                if (result.Notice == SharedDiaryNotice.TryAgain)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), token);
                    result = await Task.Run(() => check(token), token);
                }
                if (!token.IsCancellationRequested)
                    show(result.Notice == SharedDiaryNotice.TryAgain ? default : result);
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
