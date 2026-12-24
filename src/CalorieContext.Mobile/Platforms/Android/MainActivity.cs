using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

[Activity(Name = ActivityName)]
public class MainActivity : MauiAppCompatActivity
{
    private const string ActivityName = "com.lolliesoft.caloriecontext.MainActivity";
    private const string RefreshingTask = "com.lolliesoft.caloriecontext.refreshing_task_icon";
    private static WeakReference<MainActivity>? previousRecentTask;
    private static WeakReference<MainActivity>? activeRoot;
    private bool refreshPending;
    private ActivityResultLauncher documentPicker = null!;
    private TaskCompletionSource<(AndroidUri Uri, ActivityFlags Flags)?>? pendingDocument;
    private ActivityResultLauncher labelCamera = null!;
    private TaskCompletionSource<bool>? pendingLabelPhoto;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        activeRoot = new(this);
        documentPicker = RegisterForActivityResult(new ActivityResultContracts.StartActivityForResult(),
            new DocumentPickerCallback(uri => pendingDocument?.TrySetResult(uri)));
        labelCamera = RegisterForActivityResult(new ActivityResultContracts.StartActivityForResult(),
            new LabelPhotoCallback(captured => pendingLabelPhoto?.TrySetResult(captured)));

        if (Microsoft.Maui.Controls.Application.Current is App app)
        {
            SetTaskPalette(app.Palette);
            // Android 12+ already displays the adaptive icon from the activity theme.
            if (!OperatingSystem.IsAndroidVersionAtLeast(31) && savedInstanceState is null &&
                Intent?.GetBooleanExtra(RefreshingTask, false) != true)
                ShowStartupLogo(app.Palette);
        }
    }

    internal static Intent OpenDiary(Context context)
    {
        // A launcher tap while the theme picker or an editor is open must resume it.
        var root = activeRoot?.TryGetTarget(out var active) == true && !active.IsFinishing && !active.IsDestroyed
            ? active.GetType()
            : DiaryTasks.For((Microsoft.Maui.Controls.Application.Current as App)?.Palette ?? LauncherIcons.GetPalette()).Root;
        return new Intent(context, root).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
    }

    internal void SetTaskPalette(BrandPalette palette)
    {
        var color = new Android.Graphics.Color(GetColor(palette.BackgroundId));
        var icon = DiaryTasks.For(palette).Icon;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            using var builder = new ActivityManager.TaskDescription.Builder();
            builder.SetLabel("CalorieContext");
            builder.SetIcon(icon);
            builder.SetPrimaryColor(color);
            using var task = builder.Build();
            SetTaskDescription(task);
            return;
        }
#pragma warning disable CS0618, CA1422
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            using var task = new ActivityManager.TaskDescription("CalorieContext", icon, color);
            SetTaskDescription(task);
            return;
        }
        using var drawable = GetDrawable(palette.LogoId);
        if (drawable is null)
            return;

        const int size = 144;
        using var bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!);
        using var canvas = new Canvas(bitmap);
        drawable.SetBounds(0, 0, size, size);
        drawable.Draw(canvas);
        using var description = new ActivityManager.TaskDescription("CalorieContext", bitmap, color);
#pragma warning restore CS0618, CA1422
        SetTaskDescription(description);
    }

    internal void RefreshRecentTask()
    {
        if (IsFinishing || IsDestroyed || !IsTaskRoot || IsInMultiWindowMode ||
            Microsoft.Maui.Controls.Application.Current is not App app)
            return;

        var root = DiaryTasks.For(app.Palette).Root;
        if (GetType() == root) return;
        previousRecentTask = new(this);
        using var next = new Intent(this, root);
        next.AddFlags(ActivityFlags.NewTask | ActivityFlags.MultipleTask | ActivityFlags.PreviousIsTop | ActivityFlags.NoAnimation);
        next.PutExtra(RefreshingTask, true);
        try { StartActivity(next); }
        catch (Exception error) when (error is ActivityNotFoundException or Java.Lang.SecurityException)
        {
            previousRecentTask = null;
            Android.Util.Log.Warn(nameof(MainActivity), "The task icon will update on the next launch.");
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
    }

    protected override async void OnPostResume()
    {
        base.OnPostResume();
        if (Intent?.GetStringExtra(HomeWidgets.Open) is { } destination &&
            Microsoft.Maui.Controls.Application.Current is App widgetApp)
        {
            Intent.RemoveExtra(HomeWidgets.Open);
            await widgetApp.OpenWidgetAsync(destination);
        }
        if (Microsoft.Maui.Controls.Application.Current is App { PendingRecipe: { } share } host)
        {
            host.PendingRecipe = null;
            await host.OpenSharedRecipeAsync(share);
        }
        if (Intent is { } reminder && reminder.GetBooleanExtra(HealthReminders.OpenSchedule, false)
            && Microsoft.Maui.Controls.Application.Current is App app)
        {
            reminder.RemoveExtra(HealthReminders.OpenSchedule);
            await app.OpenHealthScheduleAsync();
        }
        if (Intent is { } dates && dates.GetBooleanExtra(PantryReminders.OpenDates, false)
            && Microsoft.Maui.Controls.Application.Current is App current)
        {
            dates.RemoveExtra(PantryReminders.OpenDates);
            await current.OpenPantryDatesAsync();
        }
        if (Intent is { } backup && backup.GetBooleanExtra(BackupReminders.OpenExport, false)
            && Microsoft.Maui.Controls.Application.Current is App backupApp)
        {
            backup.RemoveExtra(BackupReminders.OpenExport);
            await backupApp.OpenBackupAsync();
        }
        if (Intent is { } access && access.GetBooleanExtra(AccessReminders.OpenPremium, false))
        {
            access.RemoveExtra(AccessReminders.OpenPremium);
            if (PremiumAccess.Staged && Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page
                is NavigationPage navigation && navigation.Navigation.ModalStack.Count == 0 &&
                navigation.CurrentPage is not PremiumPage)
                await navigation.PushAsync(new PremiumPage());
        }
        if (Intent is { } recap && recap.HasExtra(RecapReminders.OpenWeek)
            && Microsoft.Maui.Controls.Application.Current is App owner)
        {
            int end = recap.GetIntExtra(RecapReminders.OpenWeek, -1);
            recap.RemoveExtra(RecapReminders.OpenWeek);
            if (end >= 6 && end < DailyNavigation.Today.DayNumber)
                await owner.OpenWeeklyRecapAsync(DateOnly.FromDayNumber(end));
        }
        ScheduleRefresh();
        if (Intent is not { } launch || !launch.GetBooleanExtra(RefreshingTask, false)
            || previousRecentTask is not { } replacement || !replacement.TryGetTarget(out var previous)
            || previous.TaskId == TaskId)
            return;

        previousRecentTask = null;
        launch.RemoveExtra(RefreshingTask);
        if (!previous.IsFinishing && !previous.IsDestroyed)
            previous.FinishAndRemoveTask();
    }

    // Do not make the first diary query compete with alarm refreshes. Wait
    // until a frame has been drawn, coalescing rapid resumes and theme changes.
    private void ScheduleRefresh()
    {
        if (refreshPending) return;
        refreshPending = true;
        var decor = Window?.DecorView;
        if (decor == null) { Refresh(); return; }
        decor.PostOnAnimation(new Java.Lang.Runnable(() => decor.Post(Refresh)));

        void Refresh()
        {
            refreshPending = false;
            if (!IsDestroyed && !IsFinishing)
                _ = ReminderPreferences.RefreshAllAsync();
        }
    }

    internal void ReportDashboardDrawn()
    {
        // Let Android measure time to the populated dashboard separately from
        // time to the initial window. The report contains no diary values.
        if (Window?.DecorView is not { } decor) return;
        decor.PostOnAnimation(new Java.Lang.Runnable(() => decor.Post(() =>
        {
            if (!IsDestroyed && !IsFinishing) ReportFullyDrawn();
        })));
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
        splash.PostOnAnimation(new Java.Lang.Runnable(() => splash.Post(() => content.RemoveView(splash))));
    }

    internal Task<AndroidUri?> PickBackupAsync() => PickDocumentAsync(
        ["application/zip", "application/x-zip-compressed", "application/octet-stream"]);

    internal Task<AndroidUri?> PickCalendarAsync() => PickDocumentAsync();

    internal async Task<bool> CaptureFoodPhotoAsync(string path)
    {
        if (pendingLabelPhoto is not null)
            return false;

        using var file = new Java.IO.File(path);
        using var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(this, $"{PackageName}.fileProvider", file)
            ?? throw new IOException("Could not open the temporary photo in Android.");
        using var clip = ClipData.NewRawUri("Food photo", uri);
        using var intent = new Intent(MediaStore.ActionImageCapture);
        intent.PutExtra(MediaStore.ExtraOutput, uri);
        intent.ClipData = clip;
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        pendingLabelPhoto = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            labelCamera.Launch(intent);
            return await pendingLabelPhoto.Task;
        }
        finally
        {
            pendingLabelPhoto = null;
            RevokeUriPermission(uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        }
    }

    internal async Task<(AndroidUri Uri, ActivityFlags Flags)?> PickDiaryFolderAsync()
    {
        using var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission |
            ActivityFlags.GrantPersistableUriPermission | ActivityFlags.GrantPrefixUriPermission);
        return await OpenDocumentPickerAsync(intent);
    }

    internal async Task<AndroidUri?> PickDocumentAsync(string[]? mimeTypes = null)
    {
        using var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        if (mimeTypes is not null) intent.PutExtra(Intent.ExtraMimeTypes, mimeTypes);
        return (await OpenDocumentPickerAsync(intent))?.Uri;
    }

    internal Task<AndroidUri?> CreateBackupDocumentAsync(string fileName) => CreateDocumentAsync(fileName,
        fileName.EndsWith(AndroidBackupFile.Extension, StringComparison.OrdinalIgnoreCase)
            ? "application/octet-stream" : "application/zip");

    internal Task<AndroidUri?> CreateCalendarDocumentAsync(string fileName) => CreateDocumentAsync(fileName, "text/calendar");

    internal async Task<AndroidUri?> CreateDocumentAsync(string fileName, string mimeType)
    {
        using var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(mimeType);
        intent.PutExtra(Intent.ExtraTitle, fileName);
        return (await OpenDocumentPickerAsync(intent))?.Uri;
    }

    internal async Task ViewHealthDocumentAsync(string path, string mimeType)
    {
        using var file = new Java.IO.File(path);
        using var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(this, $"{PackageName}.fileProvider", file)
            ?? throw new IOException("Could not open the attachment in Android.");
        using var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, mimeType);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        using var result = (await OpenDocumentPickerAsync(intent))?.Uri;
    }

    private async Task<(AndroidUri Uri, ActivityFlags Flags)?> OpenDocumentPickerAsync(Intent intent)
    {
        if (pendingDocument is not null)
            return null;
        pendingDocument = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            documentPicker.Launch(intent);
            return await pendingDocument.Task;
        }
        finally
        {
            pendingDocument = null;
        }
    }

    protected override void OnDestroy()
    {
        pendingDocument?.TrySetResult(null);
        pendingLabelPhoto?.TrySetResult(false);
        base.OnDestroy();
    }

    private sealed class LabelPhotoCallback(Action<bool> complete) : Java.Lang.Object, IActivityResultCallback
    {
        public void OnActivityResult(Java.Lang.Object? value) =>
            complete(value is ActivityResult result && result.ResultCode == (int)Result.Ok);
    }

    private sealed class DocumentPickerCallback(Action<(AndroidUri Uri, ActivityFlags Flags)?> complete) : Java.Lang.Object, IActivityResultCallback
    {
        public void OnActivityResult(Java.Lang.Object? value)
        {
            var result = value as ActivityResult;
            complete(result?.ResultCode == (int)Result.Ok && result.Data is { } data && data.Data is { } uri
                ? (uri, data.Flags) : null);
        }
    }
}
