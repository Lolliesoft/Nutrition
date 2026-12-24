using AndroidX.Core.App;
using AndroidApp = Android.App.Application;

namespace CalorieContext.Mobile;

// Delivery and Android permissions belong to this device, independent of the backed-up diary.
internal static class ReminderPreferences
{
    internal static bool Enabled
    {
        get => Preferences.Default.Get("reminders_enabled", true);
        set => Preferences.Default.Set("reminders_enabled", value);
    }

    internal static bool Health
    {
        get => Preferences.Default.Get("reminders_health", true);
        set => Preferences.Default.Set("reminders_health", value);
    }

    internal static bool Start
    {
        get => Preferences.Default.Get("reminders_fasting_start", true);
        set => Preferences.Default.Set("reminders_fasting_start", value);
    }

    internal static bool End
    {
        get => Preferences.Default.Get("reminders_fasting_end", true);
        set => Preferences.Default.Set("reminders_fasting_end", value);
    }

    internal static bool Advance
    {
        get => Preferences.Default.Get("reminders_fasting_advance", End);
        set => Preferences.Default.Set("reminders_fasting_advance", value);
    }

    internal static bool SystemAllowed => NotificationManagerCompat.From(AndroidApp.Context)?.AreNotificationsEnabled() == true;

    internal static Task RefreshAllAsync() => Task.WhenAll(
        HealthReminders.RefreshAsync(), FastingReminders.RefreshAsync(), PantryReminders.RefreshAsync(), RecapReminders.RefreshAsync(),
        BackupReminders.RefreshAsync(), AccessReminders.RefreshAsync());
}
