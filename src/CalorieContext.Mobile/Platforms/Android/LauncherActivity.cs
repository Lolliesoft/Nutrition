using Android.App;
using Android.Content;
using Android.OS;

namespace CalorieContext.Mobile;

[Activity(Name = "com.lolliesoft.caloriecontext.LauncherActivity")]
public sealed class LauncherActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Keep the diary in its own task when Android retires the previous launcher alias.
        try
        {
            using var diary = MainActivity.OpenDiary(this);
            // Resolve the current theme at tap time, including for notifications
            // created before a theme change. Forward only known navigation actions.
            if (Intent is { } source && source.Action != Intent.ActionMain)
            {
                if (source.GetStringExtra(HomeWidgets.Open) is { } destination)
                    diary.PutExtra(HomeWidgets.Open, destination);
                else if (source.GetBooleanExtra(HealthReminders.OpenSchedule, false))
                    diary.PutExtra(HealthReminders.OpenSchedule, true);
                else if (source.GetBooleanExtra(PantryReminders.OpenDates, false))
                    diary.PutExtra(PantryReminders.OpenDates, true);
                else if (source.GetBooleanExtra(BackupReminders.OpenExport, false))
                    diary.PutExtra(BackupReminders.OpenExport, true);
                else if (source.GetBooleanExtra(AccessReminders.OpenPremium, false))
                    diary.PutExtra(AccessReminders.OpenPremium, true);
                else if (source.HasExtra(RecapReminders.OpenWeek))
                    diary.PutExtra(RecapReminders.OpenWeek, source.GetIntExtra(RecapReminders.OpenWeek, -1));
            }
            StartActivity(diary);
        }
        finally { Finish(); }
    }
}
