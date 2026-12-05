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
        TargetsEditor.Load(targets);
        TargetsEditor.Edited += (_, _) => SaveError.IsVisible = false;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!SaveButton.IsEnabled)
            return;
        if (!TargetsEditor.TryRead(out var edited, out var message))
        {
            ShowError(message);
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            diary.SaveTargetEdits(original, edited);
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

    private void ShowError(string message)
    {
        SaveError.Text = message;
        SaveError.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
