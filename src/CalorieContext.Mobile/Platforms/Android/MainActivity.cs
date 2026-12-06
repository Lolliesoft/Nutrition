using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

[Activity(Name = ActivityName)]
public sealed class MainActivity : MauiAppCompatActivity
{
    private const string ActivityName = "com.lolliesoft.caloriecontext.MainActivity";
    private ActivityResultLauncher backupPicker = null!;
    private TaskCompletionSource<AndroidUri?>? pendingBackup;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        backupPicker = RegisterForActivityResult(new ActivityResultContracts.StartActivityForResult(),
            new BackupPickerCallback(uri => pendingBackup?.TrySetResult(uri)));

        if (savedInstanceState is null && Microsoft.Maui.Controls.Application.Current is App app)
            ShowStartupLogo(app.Palette);
    }

    private void ShowStartupLogo(BrandPalette palette)
    {
        var content = FindViewById<FrameLayout>(Android.Resource.Id.Content);
        if (content is null)
            return;

        var splash = new FrameLayout(this)
        {
            Clickable = true,
            ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants
        };
        splash.SetBackgroundColor(new Android.Graphics.Color(GetColor(Resource.Color.brand_splash)));
        var icon = new ImageView(this);
        icon.SetImageResource(palette.LogoId);
        var size = (int)Math.Round(88 * (Resources?.DisplayMetrics?.Density ?? 1));
        splash.AddView(icon, new FrameLayout.LayoutParams(size, size, GravityFlags.Center));
        content.AddView(splash, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        splash.PostDelayed(() => content.RemoveView(splash), 420);
    }

    internal async Task<AndroidUri?> PickBackupAsync()
    {
        using var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraMimeTypes, new[] { "application/zip", "application/x-zip-compressed", "application/octet-stream" });
        return await OpenBackupPickerAsync(intent);
    }

    internal async Task<AndroidUri?> CreateBackupDocumentAsync(string fileName)
    {
        using var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("application/zip");
        intent.PutExtra(Intent.ExtraTitle, fileName);
        return await OpenBackupPickerAsync(intent);
    }

    private async Task<AndroidUri?> OpenBackupPickerAsync(Intent intent)
    {
        if (pendingBackup is not null)
            return null;
        pendingBackup = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            backupPicker.Launch(intent);
            return await pendingBackup.Task;
        }
        finally
        {
            pendingBackup = null;
        }
    }

    protected override void OnDestroy()
    {
        pendingBackup?.TrySetResult(null);
        base.OnDestroy();
    }

    private sealed class BackupPickerCallback(Action<AndroidUri?> complete) : Java.Lang.Object, IActivityResultCallback
    {
        public void OnActivityResult(Java.Lang.Object? value)
        {
            var result = value as ActivityResult;
            complete(result?.ResultCode == (int)Result.Ok ? result.Data?.Data : null);
        }
    }
}
