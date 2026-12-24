using Android;
using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;
using System.Runtime.Versioning;
using AndroidApp = Android.App.Application;

namespace CalorieContext.Mobile;

[BroadcastReceiver(Enabled = true, Exported = false)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged,
    AlarmManager.ActionScheduleExactAlarmPermissionStateChanged])]
public sealed class HealthReminderReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        TimeZoneInfo.ClearCachedData();
        var pending = GoAsync();
        _ = FinishAsync();

        async Task FinishAsync()
        {
            try { await ReminderPreferences.RefreshAllAsync().ConfigureAwait(false); }
            finally { pending?.Finish(); }
        }
    }
}

internal static class HealthReminders
{
    internal const string OpenSchedule = "com.lolliesoft.caloriecontext.OPEN_HEALTH_SCHEDULE";
    private const string Channel = "health-schedule";
    private const string NextReminder = "health_schedule_next_reminder";
    private static readonly object Gate = new();
    internal static bool Allowed => ReminderPreferences.Enabled && ReminderPreferences.Health && NotificationsEnabled(AndroidApp.Context, Channel);
    internal static string DisabledMessage => ReminderPreferences.Enabled && ReminderPreferences.Health
        ? "Enable CalorieContext notifications in Android Settings to receive reminders."
        : "Health reminders are paused. Turn them on in CalorieContext Settings → Notifications.";

    internal static async Task<bool> RequestAccessAsync()
    {
        if (!ReminderPreferences.Enabled || !ReminderPreferences.Health || !await RequestAppAccessAsync())
            return false;
        await Task.WhenAll(FastingReminders.RefreshAsync(), PantryReminders.RefreshAsync(), RecapReminders.RefreshAsync(),
            BackupReminders.RefreshAsync(), AccessReminders.RefreshAsync());
        return Allowed;
    }

    internal static async Task<bool> RequestAppAccessAsync()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            await Permissions.CheckStatusAsync<ReminderPermission>() != PermissionStatus.Granted)
            await Permissions.RequestAsync<ReminderPermission>();
        return NotificationManagerCompat.From(AndroidApp.Context)?.AreNotificationsEnabled() == true;
    }

    internal static Task RefreshAsync() => Task.Run(() =>
    {
        lock (Gate)
        {
            try { UpdateAlarm(AndroidApp.Context); }
            catch (Exception error) when (error is SqliteException or InvalidDataException or Java.Lang.SecurityException)
            {
                Android.Util.Log.Warn(nameof(HealthReminders), "The Health Schedule reminder could not be updated.");
            }
        }
    });

    private static void UpdateAlarm(Context context)
    {
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms)
            return;
        using var intent = new Intent(context, typeof(HealthReminderReceiver));
        using var receiver = PendingIntent.GetBroadcast(context, 307, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (receiver is null)
            return;

        if (!Allowed)
        {
            alarms.Cancel(receiver);
            Preferences.Default.Remove(NextReminder);
            return;
        }

        var local = TimeZoneInfo.Local;
        var now = DateTimeOffset.UtcNow;
        long nowMillis = now.ToUnixTimeMilliseconds();
        long previouslyScheduled = Preferences.Default.Get(NextReminder, 0L);
        long earliestPending = previouslyScheduled > 0
            ? Math.Max(previouslyScheduled, now.AddDays(-HealthSchedule.ReminderHistoryDays).ToUnixTimeMilliseconds()) : 0;
        // A queued alarm can arrive after a short event has ended, including after a restart.
        var scanFrom = earliestPending > 0 && earliestPending <= nowMillis
            ? DateTimeOffset.FromUnixTimeMilliseconds(earliestPending) : now;
        long next = long.MaxValue;
        foreach (var item in App.OpenDiary(context).ReadHealthEvents())
        {
            if (item.ReminderMinutes is not int minutes)
                continue;
            foreach (var occurrence in HealthScheduleAgenda.OccurrencesAhead(item, scanFrom, local, includeEndingAtStart: true))
            {
                long due = occurrence.StartAt.ToUnixTimeMilliseconds() - minutes * 60_000L;
                if (due > nowMillis)
                {
                    next = Math.Min(next, due);
                    break;
                }
                if (earliestPending > 0 && due >= earliestPending)
                    Notify(context, occurrence);
            }
        }
        if (next == long.MaxValue)
        {
            alarms.Cancel(receiver);
            Preferences.Default.Remove(NextReminder);
        }
        else
        {
            alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, next, receiver);
            Preferences.Default.Set(NextReminder, next);
        }
    }

    internal static bool NotificationsEnabled(Context context, string channel)
    {
        if (NotificationManagerCompat.From(context)?.AreNotificationsEnabled() != true)
            return false;
        return !OperatingSystem.IsAndroidVersionAtLeast(26)
            || context.GetSystemService(Context.NotificationService) is not NotificationManager manager
            || manager.GetNotificationChannel(channel)?.Importance != NotificationImportance.None;
    }

    private static void Notify(Context context, HealthOccurrence occurrence)
    {
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager)
            return;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, "Health Schedule", NotificationImportance.Default);
            manager.CreateNotificationChannel(channel);
        }
        using var intent = new Intent(context, typeof(LauncherActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        intent.PutExtra(OpenSchedule, true);
        using var open = PendingIntent.GetActivity(context, 308, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        using var builder = new NotificationCompat.Builder(context, Channel);
        builder.SetSmallIcon(Resource.Drawable.ic_health_schedule_notification);
        builder.SetContentTitle("Health Schedule reminder");
        builder.SetContentText("Open CalorieContext to view your event.");
        builder.SetContentIntent(open);
        builder.SetAutoCancel(true);
        builder.SetOnlyAlertOnce(true);
        using var notification = builder.Build();
        if (notification is not null && Allowed)
            manager.Notify($"{occurrence.Event.Uid}:{occurrence.Key}", 0, notification);
    }

    [SupportedOSPlatform("android33.0")]
    public sealed class ReminderPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            [(Manifest.Permission.PostNotifications, true)];
    }
}
