using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Microsoft.Data.Sqlite;
using AndroidApp = Android.App.Application;

namespace CalorieContext.Mobile;

internal static class PantryReminders
{
    internal const string OpenDates = "com.lolliesoft.caloriecontext.OPEN_PANTRY_DATES";
    private const string Channel = "pantry-dates";
    private const string EnabledKey = "pantry_date_reminders";
    private const string LastKey = "pantry_last_review";
    private const string MinuteKey = "pantry_reminder_minute";
    private const string WindowKey = "pantry_reminder_days";
    private const int AlarmId = 321;
    private const int NoticeId = 322;
    private const int TestId = 323;
    private static readonly object Gate = new();
    internal static bool Enabled => Preferences.Default.Get(EnabledKey, false);
    internal static bool Allowed => ReminderPreferences.Enabled && HealthReminders.NotificationsEnabled(AndroidApp.Context, Channel);

    internal static PantryReminderSchedule Current => PantryReminderSchedule.FromSettings(
        Preferences.Default.Get(MinuteKey, 540), Preferences.Default.Get(WindowKey, 3));

    internal static Task SetAsync(bool enabled, PantryReminderSchedule schedule) => Task.Run(() =>
    {
        lock (Gate)
        {
            Preferences.Default.Set(MinuteKey, schedule.Time.Hour * 60 + schedule.Time.Minute);
            Preferences.Default.Set(WindowKey, schedule.DaysAhead);
            Preferences.Default.Set(EnabledKey, enabled);
            Schedule(AndroidApp.Context);
        }
    });

    internal static Task RefreshAsync()
    {
        if (!Enabled) return Task.CompletedTask;
        return Task.Run(() =>
        {
            lock (Gate)
            {
                try { Schedule(AndroidApp.Context); }
                catch (Exception error) when (error is SqliteException or InvalidDataException or Java.Lang.SecurityException)
                {
                    Android.Util.Log.Warn(nameof(PantryReminders), "Pantry dates could not be checked.");
                }
            }
        });
    }

    private static void Schedule(Context context)
    {
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms ||
            context.GetSystemService(Context.NotificationService) is not NotificationManager notifications)
            return;
        using var intent = new Intent(context, typeof(HealthReminderReceiver));
        using var receiver = PendingIntent.GetBroadcast(context, AlarmId, intent,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (receiver is null) return;
        // An already queued receiver can run without an activity. Pause delivery
        // before reading pantry contents, without changing the user's preferences.
        if (!Enabled || !Allowed || !PremiumAccess.Allows(PremiumFeature.Pantry))
        {
            alarms.Cancel(receiver);
            notifications.Cancel(NoticeId);
            notifications.Cancel(TestId);
            return;
        }
        EnsureChannel(notifications);
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var schedule = Current;
        var (next, due) = schedule.Check(now, Preferences.Default.Get(LastKey, -1), TimeZoneInfo.Local);
        alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, new DateTimeOffset(next).ToUnixTimeMilliseconds(), receiver);
        if (!due) return;

        int count = App.OpenDiary(context).CountKitchenReminders(today, schedule.DaysAhead);
        if (count == 0)
        {
            notifications.Cancel(NoticeId);
            return;
        }
        string when = schedule.DaysAhead switch
        {
            0 => "today",
            1 => "today or tomorrow",
            _ => $"today or in the next {schedule.DaysAhead} days"
        };
        if (Post(context, notifications, NoticeId, "Check your pantry dates",
            $"{count} {(count == 1 ? "batch has" : "batches have")} a best-before date {when}."))
            Preferences.Default.Set(LastKey, today.DayNumber);
    }

    internal static bool SendTest()
    {
        var context = AndroidApp.Context;
        if (!PremiumAccess.Allows(PremiumFeature.Pantry) || !Allowed ||
            context.GetSystemService(Context.NotificationService) is not NotificationManager notifications)
            return false;
        EnsureChannel(notifications);
        return Post(context, notifications, TestId, "Pantry reminder test", "Tap to open your best-before dates.");
    }

    private static void EnsureChannel(NotificationManager notifications)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, "Pantry dates", NotificationImportance.Default);
            notifications.CreateNotificationChannel(channel);
        }

    }

    private static bool Post(Context context, NotificationManager notifications, int id, string title, string message)
    {
        using var launch = new Intent(context, typeof(LauncherActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        launch.PutExtra(OpenDates, true);
        using var open = PendingIntent.GetActivity(context, id, launch,
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        using var builder = new NotificationCompat.Builder(context, Channel);
        builder.SetSmallIcon(Resource.Drawable.ic_health_schedule_notification);
        builder.SetContentTitle(title);
        builder.SetContentText(message);
        builder.SetContentIntent(open);
        builder.SetAutoCancel(true);
        using var notification = builder.Build();
        if (notification is null || !Allowed || !PremiumAccess.Allows(PremiumFeature.Pantry)) return false;
        notifications.Notify(id, notification);
        return true;
    }
}
