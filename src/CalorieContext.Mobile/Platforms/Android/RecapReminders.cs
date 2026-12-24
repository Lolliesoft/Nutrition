using Android.App;
using Android.Content;
using AndroidX.Core.App;
using AndroidApp = Android.App.Application;

namespace CalorieContext.Mobile;

internal static class RecapReminders
{
    internal const string OpenWeek = "com.lolliesoft.caloriecontext.OPEN_WEEK";
    private const string Channel = "weekly-recap";
    private const string EnabledKey = "recap_enabled", DayKey = "recap_weekday", TimeKey = "recap_time", LastKey = "recap_last_day";
    private const int AlarmId = 341, NoticeId = 342, TestId = 343;
    private static readonly object Gate = new();
    internal static bool Enabled => Preferences.Default.Get(EnabledKey, false);
    internal static bool Allowed => ReminderPreferences.Enabled && HealthReminders.NotificationsEnabled(AndroidApp.Context, Channel);
    internal static RecapSchedule Current => RecapSchedule.FromSettings(Preferences.Default.Get(DayKey, 1), Preferences.Default.Get(TimeKey, 540));

    internal static Task SetAsync(bool enabled, RecapSchedule schedule) => Task.Run(() =>
    {
        lock (Gate)
        {
            Preferences.Default.Set(DayKey, (int)schedule.Day);
            Preferences.Default.Set(TimeKey, schedule.Time.Hour * 60 + schedule.Time.Minute);
            Preferences.Default.Set(EnabledKey, enabled);
            Refresh(rescheduling: true);
        }
    });

    internal static Task RefreshAsync() => !Enabled ? Task.CompletedTask : Task.Run(() =>
    {
        lock (Gate)
        {
            try { Refresh(rescheduling: false); }
            catch (Java.Lang.RuntimeException)
            {
                Android.Util.Log.Warn(nameof(RecapReminders), "The recap reminder could not be refreshed.");
            }
        }
    });

    private static void Refresh(bool rescheduling)
    {
        var context = AndroidApp.Context;
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms ||
            context.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
        using var intent = new Intent(context, typeof(HealthReminderReceiver));
        using var alarm = PendingIntent.GetBroadcast(context, AlarmId, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        if (alarm == null) return;
        if (!Enabled || !Allowed || !PremiumAccess.Allows(PremiumFeature.Progress))
        {
            alarms.Cancel(alarm);
            manager.Cancel(NoticeId);
            manager.Cancel(TestId);
            return;
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, "Weekly recap", NotificationImportance.Default);
            manager.CreateNotificationChannel(channel);
        }
        var now = DateTime.Now;
        var (next, due) = Current.Check(now, Preferences.Default.Get(LastKey, -1), TimeZoneInfo.Local);
        alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, new DateTimeOffset(next).ToUnixTimeMilliseconds(), alarm);
        if (!due) return;
        // Changing a schedule after today's time should not fire an immediate notification.
        if (rescheduling || Post(manager, DateOnly.FromDateTime(now).AddDays(-1), false))
            Preferences.Default.Set(LastKey, DateOnly.FromDateTime(now).DayNumber);
    }

    internal static bool Test()
    {
        lock (Gate)
        {
            return AndroidApp.Context.GetSystemService(Context.NotificationService) is NotificationManager manager &&
                Post(manager, DailyNavigation.Today.AddDays(-1), true);
        }
    }

    private static bool Post(NotificationManager manager, DateOnly end, bool test)
    {
        if (!Enabled || !Allowed || !PremiumAccess.Allows(PremiumFeature.Progress)) return false;
        int id = test ? TestId : NoticeId;
        var context = AndroidApp.Context;
        using var launch = new Intent(context, typeof(LauncherActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        launch.PutExtra(OpenWeek, end.DayNumber);
        using var tap = PendingIntent.GetActivity(context, id, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        using var builder = new NotificationCompat.Builder(context, Channel);
        builder.SetSmallIcon(Resource.Drawable.ic_health_schedule_notification);
        builder.SetContentTitle(test ? "Weekly recap test" : "Your weekly recap is ready");
        builder.SetContentText("Tap to review your last completed week.");
        builder.SetContentIntent(tap);
        builder.SetAutoCancel(true);
        using var notice = builder.Build();
        if (notice == null) return false;
        manager.Notify(id, notice);
        return true;
    }
}
