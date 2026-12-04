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
        SodiumSwitch.IsToggled = settings.Sodium.Enabled;
        SodiumTarget.Text = settings.Sodium.Target?.ToString(CultureInfo.CurrentCulture);
        SaturatedFatSwitch.IsToggled = settings.SaturatedFat.Enabled;
        SaturatedFatTarget.Text = settings.SaturatedFat.Target?.ToString(CultureInfo.CurrentCulture);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled)
            return;

        if (!TryOptionalTarget(SodiumTarget.Text, out var sodiumTarget))
        {
            ShowError("Enter a sodium target greater than zero, or leave it blank.");
            return;
        }
        if (!TryOptionalTarget(SaturatedFatTarget.Text, out var saturatedFatTarget))
        {
            ShowError("Enter a saturated fat target greater than zero, or leave it blank.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            diary.SaveHealthAdvisorSettings(new HealthAdvisorSettings(
                new NutrientCheckSettings(SodiumSwitch.IsToggled, sodiumTarget),
                new NutrientCheckSettings(SaturatedFatSwitch.IsToggled, saturatedFatTarget)));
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

    private static bool TryOptionalTarget(string? text, out double? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!Nutrition.TryParseAmount(text, out var amount) || amount <= 0)
            return false;

        target = amount;
        return true;
    }

    private void ShowError(string message)
    {
        SettingsError.Text = message;
        SettingsError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
