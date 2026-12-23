using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Microsoft.Data.Sqlite;
using AndroidApp = Android.App.Application;

namespace CalorieContext.Mobile;

internal static class FastingReminders
{
    private const string Channel = "fasting-completion";
    private const string EndAction = "com.lolliesoft.caloriecontext.FASTING_END";
    private const string StartAction = "com.lolliesoft.caloriecontext.FASTING_START";
    private const string ArmedEndKey = "fasting_reminder_end";
    private const string ArmedStartKey = "fasting_reminder_start";
    private const string NotifiedManualStartKey = "fasting_notified_manual_start";
    private const int EndRequest = 309;
    private const int StartRequest = 312;
    private const int OpenRequest = 310;
    private const int EndNotification = 311;
    private const int StartNotification = 313;
    private const string AdvanceAction = "com.lolliesoft.caloriecontext.FASTING_ADVANCE";
    private const string ArmedAdvanceKey = "fasting_reminder_advance";
    private const int AdvanceRequest = 314;
    private const int AdvanceNotification = 315;
    private static readonly object Gate = new();
    internal static bool Allowed => ReminderPreferences.Enabled && HealthReminders.NotificationsEnabled(AndroidApp.Context, Channel);

    internal static Task RefreshAsync(DateTimeOffset? manualStart = null) => Task.Run(() =>
    {
        lock (Gate)
        {
            try { UpdateAlarms(AndroidApp.Context, manualStart); }
            catch (Exception error) when (error is SqliteException or InvalidDataException or Java.Lang.SecurityException)
            {
                Android.Util.Log.Warn(nameof(FastingReminders), "The fasting reminders could not be updated.");
            }
        }
    });

    private static void UpdateAlarms(Context context, DateTimeOffset? manualStart)
    {
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms
            || context.GetSystemService(Context.NotificationService) is not NotificationManager notifications)
            return;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, "Intermittent fasting", NotificationImportance.Default);
            notifications.CreateNotificationChannel(channel);
        }
        var starting = default(FastingStartReminder);
        var completion = default(FastingCompletion);
        var advance = default(FastingAdvanceReminder);
        bool advanceEnabled = ReminderPreferences.Advance;
        DateTimeOffset? activeEnd = null;
        bool manualDue = false;
        bool startEnabled = ReminderPreferences.Start, endEnabled = ReminderPreferences.End;
        if (Allowed && (startEnabled || endEnabled || advanceEnabled))
        {
            var now = DateTimeOffset.UtcNow;
            var zone = TimeZoneInfo.Local;
            // Recheck access on delivery. A queued start can outlive the trial.
            var plan = App.OpenDiary(context).ReadFastingPlan()?.ForAccess(PremiumAccess.Current, zone);
            if (startEnabled) starting = plan?.CheckStartReminder(now, zone, ArmedTime(ArmedStartKey)) ?? default;
            if (endEnabled) completion = plan?.CheckCompletion(now, zone, ArmedTime(ArmedEndKey)) ?? default;
            if (advanceEnabled && plan is not null)
            {
                advance = plan.CheckAdvanceReminder(now, zone, ArmedTime(ArmedAdvanceKey));
                activeEnd = plan.Check(now, zone).Active?.End;
            }
            if (startEnabled && manualStart is { } requested && PremiumAccess.Allows(PremiumFeature.Fasting)
                && plan?.Manual is { } active && active.Contains(now)
                && active.Start.ToUnixTimeMilliseconds() == requested.ToUnixTimeMilliseconds()
                && Preferences.Default.Get(NotifiedManualStartKey, 0L) != requested.ToUnixTimeMilliseconds())
            {
                manualDue = true;
                Preferences.Default.Set(NotifiedManualStartKey, requested.ToUnixTimeMilliseconds());
            }
        }

        UpdateAlarm(context, alarms, EndAction, EndRequest, ArmedEndKey, completion.NextEnd);
        UpdateAlarm(context, alarms, AdvanceAction, AdvanceRequest, ArmedAdvanceKey, advance.NextAlert);
        if (advance.EndingSoon is { } end && end > DateTimeOffset.UtcNow && Allowed && ReminderPreferences.Advance)
            Notify(context, notifications, AdvanceNotification, "Fast ending soon",
                $"Your fast ends at {end.ToLocalTime():t}.", end);
        else if (activeEnd is null || activeEnd > DateTimeOffset.UtcNow.AddMinutes(15) || completion.Due)
            notifications.Cancel(AdvanceNotification);
        UpdateAlarm(context, alarms, StartAction, StartRequest, ArmedStartKey, starting.NextStart);
        if (completion.Due && Allowed && ReminderPreferences.End)
            Notify(context, notifications, EndNotification, "Fast complete", "Your intermittent fast has ended.");
        if (!PremiumAccess.Allows(PremiumFeature.Fasting))
            notifications.Cancel(StartNotification);
        else if ((starting.Due || manualDue) && Allowed && ReminderPreferences.Start)
            Notify(context, notifications, StartNotification, "Fast started", "Your intermittent fast has started.");
    }

    private static DateTimeOffset? ArmedTime(string key)
    {
        long millis = Preferences.Default.Get(key, 0L);
        return millis > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(millis) : null;
    }

    private static void UpdateAlarm(Context context, AlarmManager alarms, string action, int request, string key, DateTimeOffset? when)
    {
        using var intent = new Intent(context, typeof(HealthReminderReceiver)).SetAction(action);
        using var alarm = PendingIntent.GetBroadcast(context, request, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (alarm is null)
            return;

        if (when is { } next)
        {
            long millis = next.ToUnixTimeMilliseconds();
            Schedule(alarms, alarm, millis);
            Preferences.Default.Set(key, millis);
        }
        else
        {
            alarms.Cancel(alarm);
            Preferences.Default.Remove(key);
        }
    }

    private static void Schedule(AlarmManager alarms, PendingIntent alarm, long millis)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || alarms.CanScheduleExactAlarms())
        {
            try
            {
                alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, millis, alarm);
                return;
            }
            catch (Java.Lang.SecurityException)
            {
                // Android can revoke special alarm access between the permission check and this call.
            }
        }
        alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, millis, alarm);
    }

    private static void Notify(Context context, NotificationManager notifications, int id, string title, string message,
        DateTimeOffset? expires = null)
    {
        using var intent = new Intent(context, typeof(LauncherActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        using var open = PendingIntent.GetActivity(context, OpenRequest, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        using var builder = new NotificationCompat.Builder(context, Channel);
        builder.SetSmallIcon(Resource.Drawable.ic_health_schedule_notification);
        builder.SetContentTitle(title);
        builder.SetContentText(message);
        if (expires.HasValue)
            builder.SetTimeoutAfter(Math.Max(1L, (long)(expires.Value - DateTimeOffset.UtcNow).TotalMilliseconds));
        builder.SetContentIntent(open);
        builder.SetAutoCancel(true);
        using var notification = builder.Build();
        if (notification is not null)
            notifications.Notify(id, notification);
    }
}
