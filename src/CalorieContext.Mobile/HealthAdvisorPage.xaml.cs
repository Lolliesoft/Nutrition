using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthAdvisorPage : ContentPage
{
    private readonly DiaryStore diary;

    internal HealthAdvisorPage(DiaryStore diary, HealthAdvisorSettings settings)
    {
        this.diary = diary;
        InitializeComponent();
        AdvisorEditor.Load(settings);
        AdvisorEditor.Edited += (_, _) => SettingsError.IsVisible = false;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled)
            return;

        if (!AdvisorEditor.TryRead(out var settings, out var message))
        {
            ShowError(message);
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            diary.SaveHealthAdvisorSettings(settings);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Health Advisor settings could not be saved. Try again.");
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        SettingsError.Text = message;
        SettingsError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
