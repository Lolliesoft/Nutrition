using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class MainActivity : MauiAppCompatActivity
{
    private ActivityResultLauncher backupPicker = null!;
    private TaskCompletionSource<AndroidUri?>? pendingBackup;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        backupPicker = RegisterForActivityResult(new ActivityResultContracts.StartActivityForResult(),
            new BackupPickerCallback(uri => pendingBackup?.TrySetResult(uri)));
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
