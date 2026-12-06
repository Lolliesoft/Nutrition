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
        using var diary = new Intent(this, typeof(MainActivity));
        diary.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        StartActivity(diary);
        Finish();
    }
}
