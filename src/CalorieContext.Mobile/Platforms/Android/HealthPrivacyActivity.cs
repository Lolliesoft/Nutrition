using Android.App;
using Android.OS;
using Android.Widget;

namespace CalorieContext.Mobile;

// The system can open this policy before there is a diary or a MAUI navigation stack.
[Activity(Name = "com.lolliesoft.caloriecontext.HealthPrivacyActivity")]
public sealed class HealthPrivacyActivity : Activity
{
    internal const string Policy = """
        Chunky Corduroy Studios Inc. provides CalorieContext. You choose what the app can read from Health Connect on this phone. It cannot add, edit or delete the original records. It does not sell readings or use them for advertising.

        Steps, distance, active calories, heart rate and sleep help you review activity and trends. You can compare sleep times with your food log and optionally use active calories to adjust today’s Dashboard allowance. Weight and body fat show the latest measurements for the selected date. Resting heart rate, blood pressure and blood glucose are separate optional readings.

        Readings refresh while the app is open. To find and compare sources, CalorieContext checks recent records for permitted types, including other reporting apps when you filter the results. The comparison itself stays in memory. The app saves your source choices and refresh settings on this device. Switch off automatic refresh in Health → Health Connect to sync manually.

        Exercise access is optional. With automatic refresh and discovery on, the Dashboard checks seven days for new sessions. Reviewing a session checks the same source and time interval for permitted distance, active calories and average heart rate. Saving or linking a workout keeps its type, duration, source, available totals and a timed reference to avoid duplicates. CalorieContext does not request routes.

        Only weights and workouts you confirm become check-ins in your private app storage. They can appear in Android backups and encrypted Windows diary transfers. Detailed workout measurements stay in the Android diary and its backups. You can also include an activity summary in a weekly PDF. Files you export may be synced or retained by the provider you choose.

        Revoke access at any time under CalorieContext in Health Connect. Saved check-ins remain until you delete them. To remove one, tap + → Add check-in, select the date, open the entry and tap Remove. Delete exported copies separately. Manage original records in Health Connect or the app that supplied them.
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
