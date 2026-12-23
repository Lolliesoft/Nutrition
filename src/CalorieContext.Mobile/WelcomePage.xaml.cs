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


    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) window.Resumed += UpdateAccess;
        UpdateAccess(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= UpdateAccess;
        base.OnDisappearing();
    }

    private void UpdateAccess(object? sender, EventArgs e)
    {
        var status = PremiumAccess.Current;
        AccessHeading.Text = status.Heading;
        AccessDetail.Text = status.IsTrial
            ? $"Barcode scanning is always free. Try recipes, Health and Windows restore until {status.TrialEnds?.ToLocalTime():g}. No automatic charge. Android backups require Premium."
            : status.Allows(PremiumFeature.ImportAndroid)
                ? "Your access includes all features and both types of backup."
                : "Keep scanning barcodes and logging food and activities for free. Restoring a backup requires Premium.";
    }

    private async void AccessClicked(object? sender, EventArgs e) => await OpenAsync(() => new PremiumPage());
    private async void PrivacyClicked(object? sender, EventArgs e) => await OpenAsync(() => new PrivacyPage());
    private async void RestoreClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new BackupImportPage(diary, selectDay) { ImportCompleted = restoreCompleted }, PremiumFeature.RestoreWindows);
    private async void ImportClicked(object? sender, EventArgs e) =>
        await OpenAsync(() => new BackupRestorePage(diary, selectDay) { RestoreCompleted = restoreCompleted }, PremiumFeature.ImportAndroid);

    private async Task OpenAsync(Func<Page> create, PremiumFeature? feature = null)
    {
        if (opening) return;
        opening = true;
        try
        {
            if (feature == null || await PremiumAccess.RequireAsync(this, feature.Value))
                await Navigation.PushAsync(create());
        }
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

    private void SkipClicked(object? sender, EventArgs e)
    {
        if (!opening) finish();
    }
}
