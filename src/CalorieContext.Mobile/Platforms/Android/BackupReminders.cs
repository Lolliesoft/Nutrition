using Android.App;
using Android.Content;
using AndroidX.Core.App;
using AndroidApp = Android.App.Application;

namespace CalorieContext.Mobile;

internal static class BackupReminders
{
    internal const string OpenExport = "com.lolliesoft.caloriecontext.OPEN_BACKUP";
    private const string Channel = "diary-backups";
    private const string Interval = "backup.interval", Anchor = "backup.anchor", LastNotice = "backup.sent";
    private const string LastSaved = "backup.verified", Protected = "backup.protected";
    private const int AlarmId = 351, NoticeId = 352;
    private static readonly object Gate = new();
    internal static int Days => Preferences.Default.Get(Interval, 0);
    internal static bool LastProtected => Preferences.Default.Get(Protected, false);
    internal static bool Allowed => ReminderPreferences.Enabled && HealthReminders.NotificationsEnabled(AndroidApp.Context, Channel);
    private static BackupSchedule Schedule => new(Days, Preferences.Default.Get(Anchor, -1), Preferences.Default.Get(LastNotice, -1));

    internal static string Status
    {
        get
        {
            long time = Preferences.Default.Get(LastSaved, 0L);
            string saved = time > 0 ? $"Last verified export on this device · {DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime():g} · " +
                (LastProtected ? "Protected" : "Standard ZIP") : "No verified export recorded for this diary on this device.";
            if (Schedule.DueAt(DateTime.Now) is not DateTime next) return saved + "\nBackup reminders off";
            if (!Allowed || !PremiumAccess.Allows(PremiumFeature.ExportAndroid)) return saved + "\nBackup reminders paused";
            return saved + (next < DateTime.Now ? "\nBackup reminder due" : $"\nNext reminder · {next:g}");
        }
    }

    internal static Task SetAsync(int days) => Task.Run(() =>
    {
        lock (Gate)
        {
            Preferences.Default.Set(Interval, days);
            if (!Preferences.Default.ContainsKey(Anchor) || Preferences.Default.Get(Anchor, 0) > DailyNavigation.Today.DayNumber)
                Preferences.Default.Set(Anchor, DailyNavigation.Today.DayNumber);
            Refresh();
        }
    });

    internal static Task VerifiedAsync(bool protect) => Task.Run(() =>
    {
        lock (Gate)
        {
            Preferences.Default.Set(LastSaved, DateTimeOffset.Now.ToUnixTimeSeconds());
            Preferences.Default.Set(Protected, protect);
            Restart();
        }
    });

    internal static void Restored()
    {
        lock (Gate)
        {
            Preferences.Default.Remove(LastSaved);
            Restart();
        }
    }

    private static void Restart()
    {
        Preferences.Default.Set(Anchor, DailyNavigation.Today.DayNumber);
        Preferences.Default.Remove(LastNotice);
        Refresh(clear: true);
    }

    internal static Task RefreshAsync() => Days == 0 ? Task.CompletedTask : Task.Run(() =>
    {
        lock (Gate) Refresh();
    });

    private static void Refresh(bool clear = false)
    {
        try
        {
            var context = AndroidApp.Context;
            if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms ||
                context.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
            using var intent = new Intent(context, typeof(HealthReminderReceiver));
            using var alarm = PendingIntent.GetBroadcast(context, AlarmId, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (alarm == null) return;
            var now = DateTime.Now;
            if (Schedule.DueAt(now) is not DateTime next || !Allowed || !PremiumAccess.Allows(PremiumFeature.ExportAndroid))
            {
                alarms.Cancel(alarm);
                manager.Cancel(NoticeId);
                return;
            }
            if (clear) manager.Cancel(NoticeId);
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                using var channel = new NotificationChannel(Channel, "Backup reminders", NotificationImportance.Default);
                manager.CreateNotificationChannel(channel);
            }
            if (next <= now)
            {
                using var launch = new Intent(context, typeof(LauncherActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
                launch.PutExtra(OpenExport, true);
                using var tap = PendingIntent.GetActivity(context, NoticeId, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
                using var builder = new NotificationCompat.Builder(context, Channel);
                builder.SetSmallIcon(Resource.Drawable.ic_health_schedule_notification);
                builder.SetContentTitle("Time to back up CalorieContext");
                builder.SetContentText("Choose where to save a new copy.");
                builder.SetContentIntent(tap);
                builder.SetAutoCancel(true);
                using var notice = builder.Build();
                if (notice == null) return;
                manager.Notify(NoticeId, notice);
                Preferences.Default.Set(LastNotice, DateOnly.FromDateTime(now).DayNumber);
                next = Schedule.DueAt(now)!.Value;
            }
            alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, new DateTimeOffset(next).ToUnixTimeMilliseconds(), alarm);
        }
        catch (Java.Lang.RuntimeException)
        {
            Android.Util.Log.Warn(nameof(BackupReminders), "The backup reminder could not be refreshed.");
        }
    }
}
