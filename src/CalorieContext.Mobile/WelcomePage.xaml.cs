using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WelcomePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> selectDay;
    private readonly Action markComplete;
    private readonly Action finish;
    private bool opening, restored;

    internal WelcomePage(DiaryStore diary, Action<DateOnly> selectDay, Action markComplete, Action finish)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        this.markComplete = markComplete;
        this.finish = finish;
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // A completed import still has a result screen. Wait until the user leaves it.
        if (restored) Dispatcher.Dispatch(finish);
    }

    private async void StartClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try
        {
            var profile = await Task.Run(diary.ReadProfileSettings);
            await Navigation.PushAsync(new ProfileSetupPage(diary, profile, finish));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Profile unavailable", "Your diary could not be opened. Try again or restore a backup.", "OK");
        }
        finally { opening = false; }
    }

    private async void RestoreClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try
        {
            var choice = await DisplayActionSheetAsync("Restore a backup", "Cancel", null, "Android backup", "Windows backup");
            if (choice == "Android backup")
                await Navigation.PushAsync(new BackupRestorePage(diary, selectDay) { RestoreCompleted = Restored });
            else if (choice == "Windows backup")
                await Navigation.PushAsync(new BackupImportPage(diary, selectDay) { ImportCompleted = Restored });
        }
        finally { opening = false; }
    }

    private void Restored()
    {
        restored = true;
        markComplete();
    }

    private void SkipClicked(object? sender, EventArgs e)
    {
        if (!opening) finish();
    }
}
