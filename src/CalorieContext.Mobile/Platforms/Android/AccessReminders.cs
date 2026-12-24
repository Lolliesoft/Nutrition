using Android.App;
using Android.Content;
using AndroidX.Core.App;
using AndroidApp = Android.App.Application;

namespace CalorieContext.Mobile;

internal static class AccessReminders
{
    internal const string OpenPremium = "com.lolliesoft.caloriecontext.OPEN_ACCESS";
    private const string Channel = "access-reminders";
    private const string Setting = "access.frequency", EnabledAt = "access.enabled-at";
    private const string LastTrial = "access.last-day", LastLocal = "access.last-local";
    private const int AlarmId = 361, NoticeId = 362;
    private static readonly object Gate = new();

    internal static AccessReminderFrequency Frequency => Preferences.Default.Get(Setting, 0) switch
    {
        1 => AccessReminderFrequency.TwoAlerts,
        2 => AccessReminderFrequency.Daily,
        _ => AccessReminderFrequency.Off
    };
    internal static bool Allowed => ReminderPreferences.Enabled && HealthReminders.NotificationsEnabled(AndroidApp.Context, Channel);

    internal static Task SetAsync(AccessReminderFrequency frequency) => Task.Run(() =>
    {
        lock (Gate)
        {
            Preferences.Default.Set(Setting, (int)frequency);
            Preferences.Default.Set(EnabledAt, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Refresh(changed: true);
        }
    });

    internal static Task RefreshAsync() => Frequency == AccessReminderFrequency.Off ? Task.CompletedTask : Task.Run(() =>
    {
        lock (Gate)
        {
            try { Refresh(changed: false); }
            catch (Java.Lang.RuntimeException)
            {
                Android.Util.Log.Warn(nameof(AccessReminders), "Access reminders could not be refreshed.");
            }
        }
    });

    private static void Refresh(bool changed)
    {
        var context = AndroidApp.Context;
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms ||
            context.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
        using var intent = new Intent(context, typeof(HealthReminderReceiver));
        using var alarm = PendingIntent.GetBroadcast(context, AlarmId, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (alarm == null) return;
        var now = DateTimeOffset.UtcNow;
        var zone = TimeZoneInfo.Local;
        var status = PremiumAccess.Current;
        int sent = Preferences.Default.Get(LastTrial, 0);
        var frequency = Frequency;
        if (!PremiumAccess.Staged || frequency == AccessReminderFrequency.Off || !Allowed ||
            status.NextChange is not { } change || status.ChangeTime(change) is not { } cutoff)
        {
            alarms.Cancel(alarm);
            manager.Cancel(NoticeId);
            return;
        }
        if (changed || sent != status.TrialDay) manager.Cancel(NoticeId);

        var schedule = new AccessReminderSchedule(frequency, sent, Preferences.Default.Get(LastLocal, -1),
            DateTimeOffset.FromUnixTimeMilliseconds(Preferences.Default.Get(EnabledAt, 0L)));
        var (next, due) = schedule.Check(status, now, zone);
        if (next.HasValue)
            alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, next.Value.ToUnixTimeMilliseconds(), alarm);
        else alarms.Cancel(alarm);
        if (!due) return;

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, "Access reminders", NotificationImportance.Low);
            manager.CreateNotificationChannel(channel);
        }
        if (!Allowed || PremiumAccess.Current != status) return;
        var expires = cutoff.AddDays(1 - status.DaysLeft) - now;
        if (expires <= TimeSpan.Zero) return;
        string heading = status.DaysLeft == 1 ? "Last day" : $"{status.DaysLeft} days left";
        string action = change.LockDay == LocalTrial.ReadOnlyDay ? "Diary becomes read-only" : "Premium required";
        using var launch = new Intent(context, typeof(LauncherActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        launch.PutExtra(OpenPremium, true);
        using var tap = PendingIntent.GetActivity(context, NoticeId, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        using var builder = new NotificationCompat.Builder(context, Channel);
        builder.SetSmallIcon(Resource.Drawable.ic_health_schedule_notification);
        builder.SetContentTitle($"{heading} · {change.Title}");
        builder.SetContentText($"{action} from {cutoff.ToLocalTime():g}. Tap to review access.");
        builder.SetContentIntent(tap);
        builder.SetAutoCancel(true);
        builder.SetTimeoutAfter((long)expires.TotalMilliseconds);
        using var notice = builder.Build();
        if (notice == null) return;
        manager.Notify(NoticeId, notice);
        Preferences.Default.Set(LastTrial, status.TrialDay);
        Preferences.Default.Set(LastLocal, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime).DayNumber);
    }
}
