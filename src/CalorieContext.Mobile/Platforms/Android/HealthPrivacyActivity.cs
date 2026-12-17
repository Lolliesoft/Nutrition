using Android.App;
using Android.OS;
using Android.Widget;

namespace CalorieContext.Mobile;

// The system can open this policy before there is a diary or a MAUI navigation stack.
[Activity(Name = "com.lolliesoft.caloriecontext.HealthPrivacyActivity")]
public sealed class HealthPrivacyActivity : Activity
{
    internal const string Policy = """
        You choose which measurements CalorieContext can read on this phone. Steps, distance and active calories describe activity. Heart rate and sleep summarize the day. Weight and body fat show the latest measurements for that date. You can separately allow resting heart rate, blood pressure and blood glucose. These show the latest reading on the selected date. Sleep insights use session times and compare them with your food log on this device. Source names identify the reporting apps.

        To find sources, CalorieContext checks recent records for the types you allow, including other apps when you filter the results. Readings and the list of sources stay in memory. Your source and refresh preferences are remembered. You can choose to include an activity summary in a weekly PDF.

        Readings only refresh while the app is open. Turn off automatic refresh in Health → Health Connect to hide these readings from Dashboard, Health and Progress and sync manually. Active calories only adjust today’s Dashboard allowance if you enable this in your profile. Readings are never used for advertising.

        Exercise access is optional. With automatic refresh and discovery on, the Dashboard checks seven days for new sessions. Review workouts and choose which sessions to save, individually or together. When you review a session, CalorieContext checks the same app and time interval for permitted distance, active calories and average heart rate. Saving or linking a session keeps its type, duration, source, available totals and a timed reference for duplicate detection in the Android diary and its backups. CalorieContext does not request routes.

        Confirmed weights and workouts are saved as check-ins and can appear in backups and Windows diary transfers. Workout measurements stay in the Android diary and its backups. Manage saved activities in Check-ins. Revoking access does not remove saved check-ins.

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
