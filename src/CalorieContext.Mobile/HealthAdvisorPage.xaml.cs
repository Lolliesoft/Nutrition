using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthAdvisorPage : ContentPage
{
    private readonly DiaryStore diary;

    internal HealthAdvisorPage(DiaryStore diary, HealthAdvisorSettings settings)
    {
        this.diary = diary;
        InitializeComponent();
        EnabledSwitch.IsToggled = settings.Enabled;
        TargetInput.Text = settings.SodiumTarget?.ToString(CultureInfo.CurrentCulture);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled)
            return;

        double? target = null;
        if (!string.IsNullOrWhiteSpace(TargetInput.Text))
        {
            if (!Nutrition.TryParseAmount(TargetInput.Text, out var amount) || amount <= 0)
            {
                ShowError("Enter a sodium target greater than zero, or leave it blank.");
                return;
            }
            target = amount;
        }

        SaveButton.IsEnabled = false;
        try
        {
            diary.SaveHealthAdvisorSettings(new HealthAdvisorSettings(EnabledSwitch.IsToggled, target));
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
