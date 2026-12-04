using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

public partial class App : Application
{
    internal static Version Version { get; } = new(typeof(App).Assembly.GetName().Version!.ToString(3));
    internal static bool CanInstallUpdates { get; } = CanStartPerUserUpdate();
    internal static ApplicationUpdates Updates { get; } = new(ApplicationUpdates.CreateHttpClient(), Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalorieContext", "ApplicationVersions"));
    internal AppearanceManager Appearance { get; private set; } = null!;
    internal DiaryBackup.PreparedBackup? BackupToRestore { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        Appearance = new AppearanceManager(this, Path.Combine(Store.DataDirectory, "appearance.json"));
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Appearance?.Dispose();
        base.OnExit(e);
    }

    internal static bool StartInstalledUpdate()
    {
        if (!CanInstallUpdates) return false;
        try { return Updates.FindReadyUpgrade(Version) is { } executable && ApplicationUpdates.Start(executable); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception) { return false; }
    }

    internal static void MarkApplicationStarted()
    {
        if (!CanInstallUpdates) return;
        try { Updates.MarkStarted(AppContext.BaseDirectory, Version); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static bool CanStartPerUserUpdate()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return false;
        using var identity = WindowsIdentity.GetCurrent();
        return !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [PdfRenderWorker.Argument])
        {
            Task.Run(PdfRenderWorker.RunAsync).GetAwaiter().GetResult();
            return 0;
        }

        if (args.Length == 0 && App.StartInstalledUpdate()) return 0;

        string dataDirectory = Store.DataDirectory;
        FileStream diaryAccess;
        try { diaryAccess = DiaryBackup.LockDiary(dataDirectory, FileShare.ReadWrite); }
        catch (IOException error) when (IsSharingViolation(error))
        {
            MessageBox.Show("CalorieContext is restoring a backup. Open the app again when it finishes.",
                "CalorieContext", MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"CalorieContext could not open the diary folder. {error.Message}", "CalorieContext",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }

        App app;
        int exitCode;
        using (diaryAccess)
        {
            var splash = new SplashScreen(typeof(App).Assembly, "Assets/caloriecontext-splash.png");
            splash.Show(autoClose: true);
            app = new App();
            app.InitializeComponent();
            exitCode = app.Run();
        }

        if (app.BackupToRestore is not { } backup) return exitCode;
        using (backup) RestoreDiary(dataDirectory, backup);

        try
        {
            if (ApplicationUpdates.Start(Path.Combine(AppContext.BaseDirectory, "CalorieContext.exe"))) return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception) { }
        MessageBox.Show("Open CalorieContext again to return to your diary.", "CalorieContext",
            MessageBoxButton.OK, MessageBoxImage.Information);
        return 1;
    }

    private static void RestoreDiary(string dataDirectory, DiaryBackup.PreparedBackup backup)
    {
        string? recovery;
        try
        {
            using var diaryAccess = DiaryBackup.LockDiary(dataDirectory, FileShare.None);
            EnsureEarlierVersionsAreClosed();
            recovery = new DiaryBackup(Path.Combine(dataDirectory, "diary.sqlite")).Restore(backup);
        }
        catch (IOException error) when (IsSharingViolation(error))
        {
            MessageBox.Show("Close any other CalorieContext windows and try restoring the backup again.",
                "Diary in use", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException or Win32Exception)
        {
            MessageBox.Show($"The backup could not be restored. {error.Message}", "CalorieContext",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var message = recovery is null ? "Your diary and health records have been restored." :
            $"Your diary and health records have been restored.\n\nA recovery backup of your previous records was saved here:\n{recovery}";
        MessageBox.Show(message, "Backup restored", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static void EnsureEarlierVersionsAreClosed()
    {
        // Older builds do not take the diary access lock.
        using var current = Process.GetCurrentProcess();
        foreach (string name in new[] { "CalorieContext", "CalorieSoft", "NutritionDiary.Wpf" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in processes)
                    if (process.Id != current.Id && !process.HasExited && process.SessionId == current.SessionId && process.MainWindowHandle != IntPtr.Zero)
                        throw new IOException("Close the other version of CalorieContext and try restoring the backup again.");
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
    }

    private static bool IsSharingViolation(IOException error) => (error.HResult & 0xffff) is 32 or 33;
}
