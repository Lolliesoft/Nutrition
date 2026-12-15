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
    private const int AlarmId = 321;
    private const int NoticeId = 322;
    private static readonly object Gate = new();
    internal static bool Enabled => Preferences.Default.Get(EnabledKey, false);
    internal static bool Allowed => HealthReminders.NotificationsEnabled(AndroidApp.Context, Channel);

    internal static Task SetAsync(bool enabled)
    {
        Preferences.Default.Set(EnabledKey, enabled);
        return RefreshAsync(cancel: !enabled);
    }

    internal static Task RefreshAsync(bool cancel = false)
    {
        if (!Enabled && !cancel) return Task.CompletedTask;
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
        if (!Enabled || !Allowed)
        {
            alarms.Cancel(receiver);
            notifications.Cancel(NoticeId);
            return;
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, "Pantry dates", NotificationImportance.Default);
            notifications.CreateNotificationChannel(channel);
        }

        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var morning = now.Date.AddHours(9);
        var next = now < morning ? morning : morning.AddDays(1);
        alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, new DateTimeOffset(next).ToUnixTimeMilliseconds(), receiver);
        if (now < morning || Preferences.Default.Get(LastKey, -1) == today.DayNumber) return;

        var rows = App.OpenDiary(context).ReadKitchenDates(today);
        int count = KitchenDate.ReminderCount(rows, today);
        notifications.Cancel(NoticeId);
        if (count > 0 && Enabled)
        {
            using var launch = new Intent(context, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
            launch.PutExtra(OpenDates, true);
            using var open = PendingIntent.GetActivity(context, NoticeId, launch,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            using var builder = new NotificationCompat.Builder(context, Channel);
            builder.SetSmallIcon(Resource.Drawable.ic_health_schedule_notification);
            builder.SetContentTitle("Check your pantry dates");
            builder.SetContentText($"{count} {(count == 1 ? "batch has" : "batches have")} a best-before date today or in the next 3 days.");
            builder.SetContentIntent(open);
            builder.SetAutoCancel(true);
            using var notification = builder.Build();
            if (notification is not null) notifications.Notify(NoticeId, notification);
        }
        Preferences.Default.Set(LastKey, today.DayNumber);
    }
}
