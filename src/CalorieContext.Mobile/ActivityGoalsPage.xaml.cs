using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ActivityGoalsPage : ContentPage
{
    private readonly DiaryStore diary;

    internal ActivityGoalsPage(DiaryStore diary, ActivityGoals goals)
    {
        this.diary = diary;
        InitializeComponent();
        Steps.Text = goals.Steps?.ToString();
        Distance.Text = goals.Kilometres?.ToString();
        Energy.Text = goals.ActiveKcal?.ToString();
        Hours.Text = (goals.SleepMinutes / 60)?.ToString();
        Minutes.Text = (goals.SleepMinutes % 60)?.ToString();
        WeeklyMinutes.Text = goals.Weekly?.Minutes?.ToString();
        WeeklySessions.Text = goals.Weekly?.Sessions?.ToString();
        WeeklyRunning.Text = goals.Weekly?.RunningKm?.ToString();
        Included.Text = goals.Allowance?.IncludedKcal.ToString();
        Cap.Text = goals.Allowance?.MaxExtraKcal.ToString();
        Adjust.IsToggled = Rule.IsVisible = goals.Allowance != null;
    }

    private void AdjustmentChanged(object? sender, ToggledEventArgs e) => Rule.IsVisible = e.Value;

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!Save.IsEnabled) return;
        if (!ActivityGoals.TryRead(Steps.Text, Distance.Text, Energy.Text, Hours.Text, Minutes.Text,
            Adjust.IsToggled, Included.Text, Cap.Text, out var goals, out var message) ||
            !WeeklyWorkoutGoals.TryRead(WeeklyMinutes.Text, WeeklySessions.Text, WeeklyRunning.Text, out var weekly, out message))
        {
            Error.Text = message;
            Error.IsVisible = true;
            SemanticScreenReader.Default.Announce(message);
            return;
        }
        Save.IsEnabled = false;
        try
        {
            await Task.Run(() => diary.SaveActivityGoals(goals with { Weekly = weekly }));
            if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Error.Text = "Couldn’t save your goals. Please try again.";
            Error.IsVisible = true;
        }
        finally { Save.IsEnabled = true; }
    }
}
