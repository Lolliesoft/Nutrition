using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ProfilePage : ContentPage
{
    private readonly DiaryStore diary;
    private bool opening;

    internal ProfilePage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            Summary.Show(diary.ReadProfileSettings());
            ProfileCards.IsVisible = true;
            ProfileError.IsVisible = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ProfileCards.IsVisible = false;
            ProfileError.IsVisible = true;
        }
    }

    private async void SetUpProfileClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new ProfileSetupPage(diary, diary.ReadProfileSettings()));

    private async void EditTargetsClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new DailyTargetsPage(diary, diary.ReadTargets()));

    private async void EditHealthAdvisorClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new HealthAdvisorPage(diary, diary.ReadHealthAdvisorSettings()));

    private async Task OpenEditorAsync(Func<ContentPage> createPage)
    {
        if (opening)
            return;
        opening = true;
        try
        {
            await Navigation.PushAsync(createPage());
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Settings unavailable", "The settings could not be loaded. Try again.", "OK");
        }
        finally
        {
            opening = false;
        }
    }
}
