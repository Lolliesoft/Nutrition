using Android.App;
using Android.OS;
using Android.Widget;

namespace CalorieContext.Mobile;

// The system can open this policy before there is a diary or a MAUI navigation stack.
[Activity(Name = "com.lolliesoft.caloriecontext.HealthPrivacyActivity")]
public sealed class HealthPrivacyActivity : Activity
{
    internal const string Policy = """
        You choose which measurements CalorieContext can read on this phone. Steps, distance and active calories describe activity. Heart rate and sleep summarize the day. Weight and body fat show the latest measurements for that date. Source names identify the reporting apps.

        To find sources, CalorieContext checks recent records for the types you allow, including other apps when you filter the results. Readings and the list of sources stay in memory. Your source and refresh preferences are remembered. You can choose to include an activity summary in a weekly PDF.

        Readings only refresh while the app is open. Turn off automatic refresh in Health → Health Connect to hide these readings from Dashboard, Health and Progress and sync manually. Active calories only adjust today’s Dashboard allowance if you enable this in your profile. Readings are never used for advertising.

        Exercise access is optional. Review workouts by date and choose individual sessions to save. CalorieContext uses the workout type and elapsed minutes. To prevent duplicates, it stores the interval and a hashed reference in the Android diary and its backups. It does not request routes.

        Confirmed weights and workouts are saved as check-ins and can appear in backups and Windows diary transfers. Manage them in Check-ins. Revoking access does not remove saved check-ins.

        CalorieContext cannot add, modify or delete Health Connect records. You can withdraw access in Health Connect under CalorieContext at any time. To manage the original records, use Health Connect or the app that supplied them.
        """;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ActionBar?.Hide();
        int pad = (int)(24 * (Resources?.DisplayMetrics?.Density ?? 1));
        var content = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        content.SetPadding(pad, 2 * pad, pad, 2 * pad);
        content.AddView(new TextView(this) { Text = "CalorieContext\nHealth Connect privacy\n", TextSize = 22 });
        content.AddView(new TextView(this) { Text = Policy, TextSize = 16 });
        var done = new Android.Widget.Button(this) { Text = "Close" };
        done.Click += (_, _) => Finish();
        content.AddView(done);
        var scroll = new Android.Widget.ScrollView(this);
        scroll.AddView(content);
        SetContentView(scroll);
    }
}
