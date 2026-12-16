using Android.App;
using Android.Content;
using Android.OS;

namespace CalorieContext.Mobile;

[Activity(Name = "com.lolliesoft.caloriecontext.RecipeShareActivity")]
public sealed class RecipeShareActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        try
        {
            if (Intent?.Action != Intent.ActionSend || Intent.Type is not ("text/plain" or "text/uri-list") ||
                Microsoft.Maui.Controls.Application.Current is not App host) return;
            // Keep just the bounded text in this process. Android can bring the existing
            // diary task forward without delivering a second intent to MainActivity.
            string? text = Intent.GetCharSequenceExtra(Intent.ExtraText)?.ToString();
            if (text is null && Intent.ClipData is { ItemCount: > 0 } clip)
                text = clip.GetItemAt(0)?.Text;
            host.PendingRecipe = RecipeShare.Read(text);
            using var open = new Intent(this, typeof(MainActivity));
            open.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
            StartActivity(open);
        }
        finally { Finish(); }
    }
}
