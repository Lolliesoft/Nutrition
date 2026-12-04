using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed partial class CalendarSyncWindow : Window
{
    private sealed record ProviderOption(CalendarProvider Value, string Label);
    private static readonly ProviderOption[] Providers = [new(CalendarProvider.Google, "Google Calendar"), new(CalendarProvider.Outlook, "Microsoft Outlook")];
    private static readonly HttpClient DefaultHttp = HealthCalendarApi.CreateHttpClient();
    private const string CalendarName = "CalorieContext Health";
    private readonly Store store;
    private readonly string? selectedUid;
    private readonly HttpClient http;
    private CancellationTokenSource? operation;
    private bool showSignIn;

    internal CalendarSyncWindow(Window owner, Store store, HealthEvent? selected, HttpClient? http = null)
    {
        this.store = store;
        this.http = http ?? DefaultHttp;
        selectedUid = selected?.Uid;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        ProviderBox.ItemsSource = Providers;
        var linked = selectedUid is null ? null : store.LinkedCalendar(selectedUid);
        ProviderBox.SelectedItem = Providers.FirstOrDefault(option => option.Value == linked)
            ?? Providers.FirstOrDefault(option => store.CalendarConnection(option.Value)?.EncryptedCredential is not null)
            ?? Providers.FirstOrDefault(option => store.PendingCalendarSignIn(option.Value) is not null) ?? Providers[0];
    }

    internal static string ProviderLabel(CalendarProvider value) => Providers.First(option => option.Value == value).Label;
    private CalendarProvider Provider => ((ProviderOption)ProviderBox.SelectedItem).Value;

    private HealthEvent? SelectedEvent() => selectedUid is null ? null : store.HealthEvents().FirstOrDefault(item => item.Uid == selectedUid);
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void Provider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ProviderBox.SelectedItem is null) return;
        ClientId.Clear();
        ClientSecret.Clear();
        IncludeDetails.IsChecked = false;
        showSignIn = false;
        Status.Text = store.CalendarSyncMessages.GetValueOrDefault(Provider, "");
        RefreshControls();
    }

    private void RefreshControls()
    {
        var connection = store.CalendarConnection(Provider);
        var local = SelectedEvent();
        var linked = local is null ? null : store.LinkedCalendar(local.Uid);
        bool connected = connection?.EncryptedCredential is not null;
        bool signedIn = connection is null && store.PendingCalendarSignIn(Provider) is not null;
        bool busy = operation is not null;
        bool eligible = local is not null && local.Repeat.Frequency == HealthRepeat.None;
        bool canShare = connected && eligible && linked is null;
        bool setup = showSignIn || !connected && !signedIn;
        ConnectionStatus.Text = connected
            ? $"Connected to {ProviderLabel(Provider)}. Choose Sync now to exchange appointments with your connected calendar."
            : signedIn ? $"Signed in to {ProviderLabel(Provider)}. Select Finish connecting to create {CalendarName}."
            : connection is not null ? "Disconnected. Sign in to the account that owns your connected calendar to resume sync."
            : $"Sign in to create a separate calendar named {CalendarName}.";
        RegistrationHelp.Text = Provider == CalendarProvider.Google
            ? "Use a Google Cloud Desktop app OAuth client with the Calendar API enabled."
            : $"Use a Microsoft Entra desktop app registration with delegated Calendars.ReadWrite permission and the redirect URI http://localhost{CalendarAuthorization.CallbackPath}.";
        SignInForm.Visibility = Show(setup);
        GoogleSecret.Visibility = Show(Provider == CalendarProvider.Google);
        EnableCalendarApi.Visibility = Show(!connected && Provider == CalendarProvider.Google);
        ConnectButton.Content = setup ? "_Sign in in browser…" : "_Sign in again…";
        FinishButton.Visibility = Show(signedIn);
        SyncButton.Visibility = Show(connected);
        DisconnectButton.Visibility = Show(connected || signedIn);
        ForgetButton.Visibility = Show(!connected && connection is not null);
        EventStatus.Text = local is null ? "Select an appointment in the health schedule to share it."
            : linked is CalendarProvider current ? $"{local.Title} · Linked to {ProviderLabel(current)}"
            : eligible ? local.Title : $"{local.Title} · Sync is available for one-time appointments.";
        if (eligible && linked is null && !connected)
            EventStatus.Text += signedIn ? "\nFinish connecting to share this appointment." : "\nSign in to share this appointment.";
        ShareButton.Visibility = IncludeDetails.Visibility = Show(linked is null && eligible);
        PrivacyNote.Visibility = IncludeDetails.Visibility;
        StopButton.Visibility = Show(linked == Provider);

        ProviderBox.IsEnabled = SignInForm.IsEnabled = ConnectButton.IsEnabled = DisconnectButton.IsEnabled = ForgetButton.IsEnabled = !busy;
        FinishButton.IsEnabled = EnableCalendarApi.IsEnabled = !busy;
        IncludeDetails.IsEnabled = ShareButton.IsEnabled = canShare && !busy;
        StopButton.IsEnabled = !busy;
        SyncButton.IsEnabled = connected && !busy;
        CloseButton.IsEnabled = !busy;
        CancelWork.Visibility = Show(busy);
    }

    private void Registration_Click(object sender, RoutedEventArgs e)
        => OpenSetupPage(Provider == CalendarProvider.Google ? "https://console.cloud.google.com/auth/clients"
            : "https://entra.microsoft.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade");

    private void GoogleCalendarApi_Click(object sender, RoutedEventArgs e)
        => OpenSetupPage("https://console.cloud.google.com/apis/library/calendar-json.googleapis.com");

    private void OpenSetupPage(string url)
    {
        try { OpenBrowser(new Uri(url)); }
        catch (Win32Exception) { Status.Text = "Windows could not open the default browser."; }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (!showSignIn && (store.CalendarConnection(Provider)?.EncryptedCredential is not null || store.PendingCalendarSignIn(Provider) is not null))
        {
            showSignIn = true;
            RefreshControls();
            ClientId.Focus();
            return;
        }
        string id = ClientId.Text.Trim();
        string secret = ClientSecret.Password.Trim();
        await RunAsync("Complete calendar sign-in in your browser.", async cancel =>
        {
            var existing = store.CalendarConnection(Provider);
            var auth = new CalendarAuthorization(http, Provider);
            var access = await auth.SignInAsync(id, secret, OpenBrowser,
                () => Status.Text = "Browser response received. Completing calendar sign-in…", cancel);
            await CompleteConnectionAsync(existing, access, cancel);
        }, signIn: true);
    }

    private async void FinishConnection_Click(object sender, RoutedEventArgs e) => await RunAsync("Finishing calendar connection…", async cancel =>
    {
        if (store.CalendarConnection(Provider) is not null || store.PendingCalendarSignIn(Provider) is not { } encrypted)
            throw new CalendarSyncException("The calendar sign-in changed. Reopen Calendar sync to continue.");
        var credential = await CalendarCredentialProtection.UnprotectAsync(encrypted);
        var access = await new CalendarAuthorization(http, Provider).RefreshAsync(credential, cancel);
        await CompleteConnectionAsync(null, access, cancel);
    });

    private async Task CompleteConnectionAsync(CalendarSyncConnection? existing, CalendarAccess access, CancellationToken cancel)
    {
        var encrypted = await CalendarCredentialProtection.ProtectAsync(access.Credential);
        cancel.ThrowIfCancellationRequested();
        string calendarId;
        var api = HealthCalendarApi.For(Provider, http, access.AccessToken, existing?.CalendarId ?? "");
        if (existing is not null)
        {
            Status.Text = "Checking access to your connected calendar…";
            await api.VerifyCalendarAsync(cancel);
            calendarId = existing.CalendarId;
        }
        else
        {
            store.SavePendingCalendarSignIn(Provider, encrypted);
            ClearSignInForm();
            RefreshControls();
            Status.Text = $"Sign-in complete. Creating {CalendarName}…";
            calendarId = await api.CreateCalendarAsync(CalendarName, cancel);
        }
        store.SaveCalendarConnection(Provider, calendarId, encrypted);
        ClearSignInForm();
        Status.Text = $"Connected. Open your dedicated calendar in {ProviderLabel(Provider)} to add or edit online appointments.";
    }

    private void ClearSignInForm()
    {
        ClientSecret.Clear();
        ClientId.Clear();
        showSignIn = false;
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e) => await RunAsync("Disconnecting…", _ =>
    {
        if (store.CalendarConnection(Provider) is { } connection)
        {
            store.SaveCalendarConnection(Provider, connection.CalendarId, null);
            Status.Text = "Disconnected. Sign in again to reconnect the saved calendar.";
        }
        else
        {
            store.ClearPendingCalendarSignIn(Provider);
            Status.Text = "Signed out. Sign in to create a calendar.";
        }
        ClearSignInForm();
        return Task.CompletedTask;
    });

    private async void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Clear this connection and its event links while keeping your appointments in both calendars?",
            "Forget connection", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync("Clearing the connection…", _ =>
        {
            if (store.CalendarConnection(Provider) is { EncryptedCredential: null }) store.ForgetCalendarConnection(Provider);
            Status.Text = "Connection cleared. Sign in to create a new sync calendar.";
            return Task.CompletedTask;
        });
    }

    private async void Share_Click(object sender, RoutedEventArgs e) => await RunAsync("Linking appointment…", _ =>
    {
        if (store.CalendarConnection(Provider)?.EncryptedCredential is null || SelectedEvent() is not { } item)
            throw new CalendarSyncException("Connect the calendar and select an appointment before sharing.");
        store.QueueCalendarEvent(Provider, item, IncludeDetails.IsChecked == true);
        Status.Text = "Appointment queued. Choose Sync now to share it.";
        return Task.CompletedTask;
    });

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (selectedUid is null || MessageBox.Show(this, "Stop syncing this appointment and keep both existing copies?",
            "Stop syncing appointment", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync("Removing the appointment link…", _ =>
        {
            store.StopCalendarEvent(Provider, selectedUid);
            IncludeDetails.IsChecked = false;
            Status.Text = "Appointment link removed.";
            return Task.CompletedTask;
        });
    }

    private async void Sync_Click(object sender, RoutedEventArgs e) => await RunAsync("Syncing appointments…", async cancel =>
    {
        if (store.CalendarConnection(Provider) is not { EncryptedCredential: { } encrypted } connection)
            throw new CalendarSyncException("Sign in to sync appointments.");
        var credential = await CalendarCredentialProtection.UnprotectAsync(encrypted);
        var access = await new CalendarAuthorization(http, Provider).RefreshAsync(credential, cancel);
        if (access.Credential != credential)
            store.SaveCalendarConnection(Provider, connection.CalendarId, await CalendarCredentialProtection.ProtectAsync(access.Credential));

        var api = HealthCalendarApi.For(Provider, http, access.AccessToken, connection.CalendarId);
        var sync = new HealthCalendarSync(store.CalendarSchedule(Provider), api, TimeZoneInfo.Local);
        var result = await sync.RunAsync(ResolveConflict, cancel);
        Status.Text = $"Sync complete. {result.Sent:N0} sent, {result.Received:N0} received, {result.Removed:N0} removed.";
        if (result.Skipped > 0) Status.Text += $" {result.Skipped:N0} unsupported.";
        if (result.Deferred > 0) Status.Text += $" {result.Deferred:N0} deferred. Sync again to review.";
    });

    private async Task RunAsync(string status, Func<CancellationToken, Task> action, bool signIn = false)
    {
        if (operation is not null) return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        if (signIn) cancellation.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            RefreshControls();
            Status.Text = status;
            using var lease = store.LockCalendarSync();
            await action(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status.Text = "Calendar operation stopped. Choose the calendar action again to continue.";
        }
        catch (OperationCanceledException)
        {
            Status.Text = "The calendar provider took too long to respond. Try the calendar action again.";
        }
        catch (CalendarSyncException ex) { Status.Text = ex.Message; }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or Win32Exception or JsonException)
        {
            Status.Text = "CalorieContext could not complete the calendar request. Check the connection and try again.";
        }
        catch (Exception ex) when (HealthRecordEdit.IsRecordError(ex) || ex is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            Status.Text = "CalorieContext could not save or read the calendar changes. Reopen Calendar sync and try again.";
        }
        finally
        {
            store.CalendarSyncMessages[Provider] = Status.Text;
            operation = null;
            RefreshControls();
        }
    }

    private CalendarSyncChoice ResolveConflict(CalendarSyncConflict conflict)
    {
        string cloud = ProviderLabel(Provider);
        var local = conflict.Local is { } item ? CalendarFields.FromHealthEvent(item, TimeZoneInfo.Local) : null;
        string localAction = local is null ? "Remove online event" : conflict.Remote is null ? "Restore online event" : "Use CalorieContext";
        string remoteAction = conflict.Remote is null ? "Remove CalorieContext event" : $"Use {cloud}";
        var dialog = new Window
        {
            Title = "Review calendar change", Owner = this, Style = (Style)FindResource("AppWindow"), Width = 540,
            SizeToContent = SizeToContent.Height, MaxHeight = SystemParameters.WorkArea.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        var choice = CalendarSyncChoice.Later;
        var panel = new DockPanel { Margin = new Thickness(14) };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        void AddChoice(string label, CalendarSyncChoice option)
        {
            var button = new Button { Content = label, IsCancel = option == CalendarSyncChoice.Later };
            button.Click += (_, _) => { choice = option; dialog.DialogResult = true; };
            buttons.Children.Add(button);
        }
        AddChoice(localAction, CalendarSyncChoice.UseLocal);
        AddChoice(remoteAction, CalendarSyncChoice.UseRemote);
        AddChoice("Later", CalendarSyncChoice.Later);
        var details = new TextBlock
        {
            Text = $"{conflict.Reason}\n\nCalorieContext\n{Describe(local)}\n\n{cloud}\n{Describe(conflict.Remote)}",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 3, 10)
        };
        panel.Children.Add(new ScrollViewer { Content = details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dialog.Content = panel;
        dialog.ShowDialog();
        return choice;
    }

    private static string Describe(CalendarFields? item)
    {
        if (item is null) return "Removed";
        string date = item.AllDay ? $"{item.Start:d} – {item.End.AddDays(-1):d} (all day)"
            : $"{item.Start.ToLocalTime():g} – {item.End.ToLocalTime():g}";
        return item.Title + "\n" + date + (item.Location.Length == 0 ? "" : "\n" + item.Location);
    }

    private void CancelWork_Click(object sender, RoutedEventArgs e) => operation?.Cancel();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (operation is not null) { operation.Cancel(); e.Cancel = true; }
        base.OnClosing(e);
    }

    private static void OpenBrowser(Uri url) => Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
}
