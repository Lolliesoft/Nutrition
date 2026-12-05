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
            var targets = diary.ReadTargets();
            var advisor = diary.ReadHealthAdvisorSettings();
            CaloriesValue.Text = TargetText(targets.Calories, "kcal");
            ProteinValue.Text = TargetText(targets.Protein, "g");
            CarbsValue.Text = TargetText(targets.Carbs, "g");
            FatValue.Text = TargetText(targets.Fat, "g");
            SodiumValue.Text = CheckText(advisor.Sodium, "mg");
            SaturatedFatValue.Text = CheckText(advisor.SaturatedFat, "g");
            ProfileCards.IsVisible = true;
            ProfileError.IsVisible = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ProfileCards.IsVisible = false;
            ProfileError.IsVisible = true;
        }
    }

    private static string TargetText(double? value, string unit) =>
        value is double known ? DiaryTargets.Format(known, unit) : "Not set";

    private static string CheckText(NutrientCheckSettings settings, string unit)
    {
        if (!settings.Enabled)
            return "Off";
        return settings.Target is double target ? $"On · {DiaryTargets.Format(target, unit)}" : "On";
    }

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
