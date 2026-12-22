using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WelcomePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> selectDay;
    private readonly Action restoreCompleted;
    private readonly Action finish;
    private bool opening;

    internal WelcomePage(DiaryStore diary, Action<DateOnly> selectDay, Action restoreCompleted, Action finish)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        this.restoreCompleted = restoreCompleted;
        this.finish = finish;
        InitializeComponent();
    }


    private async void PrivacyClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        try { await Navigation.PushAsync(new PrivacyPage()); }
        finally { opening = false; }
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
            if (choice == "Android backup" && await PremiumAccess.RequireAsync(this, PremiumFeature.ImportAndroid))
                await Navigation.PushAsync(new BackupRestorePage(diary, selectDay) { RestoreCompleted = restoreCompleted });
            else if (choice == "Windows backup" && await PremiumAccess.RequireAsync(this, PremiumFeature.RestoreWindows))
                await Navigation.PushAsync(new BackupImportPage(diary, selectDay) { ImportCompleted = restoreCompleted });
        }
        finally { opening = false; }
    }


    private void SkipClicked(object? sender, EventArgs e)
    {
        if (!opening) finish();
    }
}
