using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class DailyTargetsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DiaryTargets original;

    internal DailyTargetsPage(DiaryStore diary, DiaryTargets targets)
    {
        this.diary = diary;
        original = targets;
        InitializeComponent();
        CaloriesInput.Text = targets.Calories?.ToString(CultureInfo.CurrentCulture);
        ProteinInput.Text = targets.Protein?.ToString(CultureInfo.CurrentCulture);
        CarbsInput.Text = targets.Carbs?.ToString(CultureInfo.CurrentCulture);
        FatInput.Text = targets.Fat?.ToString(CultureInfo.CurrentCulture);
        foreach (var input in new[] { CaloriesInput, ProteinInput, CarbsInput, FatInput })
            input.TextChanged += TargetChanged;
    }

    private void TargetChanged(object? sender, TextChangedEventArgs e) => SaveError.IsVisible = false;

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled)
            return;
        if (!ReadTarget(CaloriesInput, original.Calories, "calorie", out var calories)
            || !ReadTarget(ProteinInput, original.Protein, "protein", out var protein)
            || !ReadTarget(CarbsInput, original.Carbs, "carb", out var carbs)
            || !ReadTarget(FatInput, original.Fat, "fat", out var fat))
            return;

        SaveButton.IsEnabled = false;
        try
        {
            diary.SaveTargetEdits(original, new DiaryTargets(calories, protein, carbs, fat));
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError("Daily targets could not be saved. Try again.");
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private bool ReadTarget(Entry input, double? saved, string name, out double? target)
    {
        if (DiaryTargets.TryParseOptional(input.Text, saved, out target))
            return true;

        ShowError($"Enter a {name} target greater than zero, or leave it blank.");
        return false;
    }

    private void ShowError(string message)
    {
        SaveError.Text = message;
        SaveError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
