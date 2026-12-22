using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class PantryReminderPage : ContentPage
{
    private bool busy;

    internal PantryReminderPage()
    {
        InitializeComponent();
        var schedule = PantryReminders.Current;
        Daily.IsToggled = PantryReminders.Enabled;
        At.Time = schedule.Time.ToTimeSpan();
        Range.ItemsSource = PantryReminderSchedule.Windows.Select(PantryReminderSchedule.WindowLabel).ToArray();
        Range.SelectedIndex = Array.IndexOf(PantryReminderSchedule.Windows, schedule.DaysAhead);
    }

    private async void TestClicked(object? sender, EventArgs e) => await ApplyAsync(test: true);
    private async void SaveClicked(object? sender, EventArgs e) => await ApplyAsync(test: false);

    private async Task ApplyAsync(bool test)
    {
        if (busy) return;
        bool enable = Daily.IsToggled;
        busy = true;
        Content.IsEnabled = false;
        try
        {
            if ((test || enable) && !await PremiumAccess.RequireAsync(this, PremiumFeature.Pantry)) return;
            if ((test || enable) && !ReminderPreferences.Enabled)
            {
                await DisplayAlertAsync("Reminders paused", "Turn on Notifications in CalorieContext Settings first.", "OK");
                return;
            }
            if ((test || enable) && (!await HealthReminders.RequestAppAccessAsync() || !PantryReminders.Allowed))
            {
                if (await DisplayAlertAsync("Notifications off", "Enable pantry notifications in Android Settings.", "Settings", "Cancel"))
                    AppInfo.Current.ShowSettingsUI();
                return;
            }
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (test)
            {
                Status.Text = PantryReminders.SendTest() ? "Test sent. Your daily reminder settings are unchanged."
                    : "Test unavailable. Check notification permissions.";
                Status.IsVisible = true;
                return;
            }
            if (At.Time is not TimeSpan time || Range.SelectedIndex < 0)
            {
                await DisplayAlertAsync("Reminder details", "Choose a time and date range.", "OK");
                return;
            }
            await PantryReminders.SetAsync(enable, new(TimeOnly.FromTimeSpan(time), PantryReminderSchedule.Windows[Range.SelectedIndex]));
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or Java.Lang.SecurityException or PermissionException)
        {
            await DisplayAlertAsync("Reminders unavailable", "Check notification permissions and try again.", "OK");
        }
        finally
        {
            Content.IsEnabled = true;
            busy = false;
        }
    }
}
