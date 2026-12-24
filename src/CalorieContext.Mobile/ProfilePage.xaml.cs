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

    private int generation;

    protected override void OnDisappearing()
    {
        generation++;
        base.OnDisappearing();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++generation;
        try
        {
            var ((settings, body), upcoming) = await Task.Run(() => (diary.ReadProfile(), diary.ReadUpcomingTargetDay()));
            if (request != generation) return;
            ScheduledTargetInfo.IsVisible = upcoming.HasValue;
            ScheduledTargetInfo.Text = upcoming is { } start
                ? $"The daily targets below start {start:MMM d}. Today’s targets stay the same."
                : null;
            Summary.Show(settings);
            BodySummary.Show(body);
            PersonalSummary.Show(settings, body);
            ProfileCards.IsVisible = true;
            ProfileError.IsVisible = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != generation) return;
            ProfileCards.IsVisible = false;
            ProfileError.IsVisible = true;
        }
    }

    private async void SetUpProfileClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new ProfileSetupPage(diary, diary.ReadProfileSettings()));

    private async void ActivityGoalsClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new ActivityGoalsPage(diary, diary.ReadActivityHistory()));

    private async void HistoryClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new TargetHistoryPage(diary));

    private async void ChooseTargetsClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new ProfileSetupPage(diary, diary.ReadProfileSettings(), targetsOnly: true));

    private async void EditTargetsClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new DailyTargetsPage(diary, diary.ReadProfileSettings()));

    private async void EditHealthAdvisorClicked(object? sender, EventArgs e)
    {
        if (await PremiumAccess.RequireAsync(this, PremiumFeature.Health))
            await OpenEditorAsync(() => new HealthAdvisorPage(diary, diary.ReadHealthAdvisorSettings()));
    }

    private async void EditBodyClicked(object? sender, EventArgs e) =>
        await OpenEditorAsync(() => new BodyProfilePage(diary, diary.ReadBodyProfile()));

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
