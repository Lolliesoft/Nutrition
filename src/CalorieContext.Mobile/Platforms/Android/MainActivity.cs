using Android.App;
using Android.Content;
using Android.Graphics;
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
    private const string RefreshingTask = "com.lolliesoft.caloriecontext.refreshing_task_icon";
    private static WeakReference<MainActivity>? previousRecentTask;
    private ActivityResultLauncher backupPicker = null!;
    private TaskCompletionSource<AndroidUri?>? pendingBackup;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        backupPicker = RegisterForActivityResult(new ActivityResultContracts.StartActivityForResult(),
            new BackupPickerCallback(uri => pendingBackup?.TrySetResult(uri)));

        if (Microsoft.Maui.Controls.Application.Current is App app)
        {
            SetTaskPalette(app.Palette);
            if (savedInstanceState is null && Intent?.GetBooleanExtra(RefreshingTask, false) != true)
                ShowStartupLogo(app.Palette);
        }
    }

    internal void SetTaskPalette(BrandPalette palette)
    {
        using var drawable = GetDrawable(palette.LogoId);
        if (drawable is null)
            return;

        const int size = 144;
        using var bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!);
        using var canvas = new Canvas(bitmap);
        drawable.SetBounds(0, 0, size, size);
        drawable.Draw(canvas);
        // Android Recents consumes a persisted bitmap on launchers that only support task icon files.
#pragma warning disable CS0618, CA1422
        using var description = new ActivityManager.TaskDescription("CalorieContext", bitmap,
            new Android.Graphics.Color(GetColor(palette.BackgroundId)));
#pragma warning restore CS0618, CA1422
        SetTaskDescription(description);
    }

    internal void RefreshRecentTask()
    {
        if (IsFinishing || IsDestroyed || !IsTaskRoot || IsInMultiWindowMode)
            return;

        // Some launchers keep the icon cached for the lifetime of a task. Skip the current singleTop activity.
        previousRecentTask = new(this);
        using var next = new Intent(this, typeof(MainActivity));
        next.AddFlags(ActivityFlags.NewTask | ActivityFlags.MultipleTask | ActivityFlags.PreviousIsTop | ActivityFlags.NoAnimation);
        next.PutExtra(RefreshingTask, true);
        StartActivity(next);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
    }

    protected override async void OnPostResume()
    {
        base.OnPostResume();
        if (Intent is { } reminder && reminder.GetBooleanExtra(HealthReminders.OpenSchedule, false)
            && Microsoft.Maui.Controls.Application.Current is App app)
        {
            reminder.RemoveExtra(HealthReminders.OpenSchedule);
            await app.OpenHealthScheduleAsync();
        }
        _ = HealthReminders.RefreshAsync();
        if (Intent is not { } launch || !launch.GetBooleanExtra(RefreshingTask, false)
            || previousRecentTask is not { } replacement || !replacement.TryGetTarget(out var previous)
            || previous.TaskId == TaskId)
            return;

        previousRecentTask = null;
        launch.RemoveExtra(RefreshingTask);
        if (!previous.IsFinishing && !previous.IsDestroyed)
            previous.FinishAndRemoveTask();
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
