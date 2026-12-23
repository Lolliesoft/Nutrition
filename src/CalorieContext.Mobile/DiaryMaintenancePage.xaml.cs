using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DiaryMaintenancePage : ContentPage
{
    private readonly DiaryStore diary;
    private DiaryStorage? storage;
    private bool busy;

    internal DiaryMaintenancePage(DiaryStore diary)
    {
        InitializeComponent();
        this.diary = diary;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RunAsync(verify: false);
    }

    private async void CheckClicked(object? sender, EventArgs e) => await RunAsync(verify: true);

    private async void CompactClicked(object? sender, EventArgs e)
    {
        if (busy || storage == null || storage.ReusableBytes == 0) return;
        if (await DisplayAlertAsync("Compact diary?",
                $"Keep a recent backup first. Allow {Size(storage.TemporaryBytes)} of temporary space. " +
                "The app checks the diary before and after compacting. Leave this screen open until it finishes.",
                "Compact", "Cancel"))
            await RunAsync(verify: true, compact: true);
    }

    private async Task RunAsync(bool verify, bool compact = false)
    {
        if (busy) return;
        busy = Spinner.IsVisible = Spinner.IsRunning = true;
        Check.IsEnabled = Compact.IsEnabled = false;
        Status.Text = compact ? "Checking and compacting…" : verify ? "Checking diary…" : "Reading storage…";
        try
        {
            if (compact)
            {
                var (before, after) = await Task.Run(() => diary.CompactDiary());
                storage = after;
                long difference = before.DatabaseBytes - after.DatabaseBytes;
                Status.Text = difference > 0 ? $"Check passed. Diary size reduced by {Size(difference)}."
                    : "Check passed. No further space saved.";
            }
            else
            {
                storage = await Task.Run(() => diary.ReadStorage(verify));
                Status.Text = verify ? "Check passed. The database and record links look good."
                    : storage.ReusableBytes == 0 ? "No unused pages to compact." : "";
            }
            DatabaseSize.Text = Size(storage.DatabaseBytes);
            FoodCount.Text = storage.FoodEntries == 1 ? "1 food entry" : $"{storage.FoodEntries:N0} food entries";
            DocumentSize.Text = $"Includes {Size(storage.AttachmentBytes)} of health documents";
            Reusable.Text = Size(storage.ReusableBytes);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            storage = null;
            Status.Text = error switch
            {
                InvalidDataException => error.Message,
                SqliteException { SqliteErrorCode: 5 or 6 } => "Diary is in use. Finish other changes and run the check again.",
                SqliteException { SqliteErrorCode: 13 } or IOException => "Check available device storage and try again.",
                _ => "Couldn’t verify the diary. Keep your last good backup and try again."
            };
        }
        finally
        {
            busy = Spinner.IsVisible = Spinner.IsRunning = false;
            Check.IsEnabled = true;
            Compact.IsEnabled = storage is { ReusableBytes: > 0 };
        }
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1_000_000_000 => $"{bytes / 1_000_000_000d:N2} GB",
        >= 1_000_000 => $"{bytes / 1_000_000d:N2} MB",
        >= 1_000 => $"{bytes / 1_000d:N1} KB",
        _ => $"{bytes:N0} B"
    };
}
