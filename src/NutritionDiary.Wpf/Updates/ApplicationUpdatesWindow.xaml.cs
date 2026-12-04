using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace NutritionDiary.Wpf;

internal sealed partial class ApplicationUpdatesWindow : Window
{
    private readonly ApplicationUpdates updates;
    private readonly Version current;
    private ApplicationRelease? release;
    private CancellationTokenSource? operation;
    private bool restarting;

    internal ApplicationUpdatesWindow(Window owner, ApplicationUpdates updates, Version current)
    {
        InitializeComponent();
        Owner = owner;
        this.updates = updates;
        this.current = current;
        InstalledVersion.Text = $"Installed version {current}";
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= Window_Loaded;
        await CheckAsync();
    }

    private async void Check_Click(object sender, RoutedEventArgs e) => await CheckAsync();

    private async Task CheckAsync()
    {
        release = null;
        UpdateDetails.Text = "";
        await RunAsync("Checking GitHub Releases…", async cancel =>
        {
            var result = await updates.CheckAsync(current, cancel);
            release = result.Available;
            UpdateStatus.Text = (result.Latest, release) switch
            {
                (null, _) => "No public application release is available yet.",
                (_, { } available) => $"CalorieContext {available.Version} is available ({available.Bytes / (1024d * 1024):0.#} MB).",
                (var latest, _) when latest <= current => "You have the latest version of CalorieContext.",
                (var latest, _) => $"Version {latest} is listed, but a verified Windows x64 package is unavailable."
            };
            if (release is not null)
                UpdateDetails.Text = App.CanInstallUpdates
                    ? "Installing restarts CalorieContext and reopens your existing diary."
                    : "Run the Windows x64 build under your regular Windows account to install this update.";
        });
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (release is not { } selected || !App.CanInstallUpdates) return;
        await RunAsync($"Downloading CalorieContext {selected.Version}…", async cancel =>
        {
            int lastPercent = -1;
            var progress = new Progress<int>(percent =>
            {
                if (operation?.Token != cancel || percent <= lastPercent) return;
                lastPercent = percent;
                UpdateProgress.IsIndeterminate = percent == 100;
                UpdateProgress.Value = percent;
                UpdateStatus.Text = percent < 100
                    ? $"Downloading CalorieContext {selected.Version}… {percent}%"
                    : "Verifying and preparing the update…";
            });
            string executable = await updates.InstallAsync(selected, progress, cancel);
            cancel.ThrowIfCancellationRequested();
            if (!ApplicationUpdates.Start(executable)) throw new IOException("CalorieContext could not open the new version.");
            restarting = true;
            Application.Current.Shutdown();
        });
    }

    private async Task RunAsync(string status, Func<CancellationToken, Task> action)
    {
        if (operation is not null) return;
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        operation = cancel;
        UpdateStatus.Text = status;
        UpdateProgress.IsIndeterminate = true;
        UpdateProgress.Value = 0;
        UpdateProgress.Visibility = Visibility.Visible;
        RefreshButtons();
        try { await action(cancel.Token); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { UpdateStatus.Text = "Update check or download cancelled."; }
        catch (OperationCanceledException) { UpdateStatus.Text = "The connection timed out. Try again when your connection is available."; }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            UpdateStatus.Text = "GitHub temporarily limited release requests. Try again later.";
        }
        catch (HttpRequestException) { UpdateStatus.Text = "Could not reach the application release. Check your connection and try again."; }
        catch (JsonException) { UpdateStatus.Text = "The release information was unreadable. Try again later."; }
        catch (InvalidDataException error) { UpdateStatus.Text = error.Message; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            UpdateStatus.Text = "The update could not be installed. CalorieContext can continue running this version.";
        }
        finally
        {
            operation = null;
            if (!restarting)
            {
                UpdateProgress.Visibility = Visibility.Collapsed;
                RefreshButtons();
            }
        }
    }

    private void RefreshButtons()
    {
        CheckButton.IsEnabled = operation is null;
        InstallButton.IsEnabled = operation is null && release is not null && App.CanInstallUpdates;
        CloseButton.Content = operation is null ? "_Close" : "_Cancel";
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (operation is not null) operation.Cancel();
        else Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (operation is null || restarting) return;
        e.Cancel = true;
        operation.Cancel();
    }
}
