using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class NotificationSettingsPage : ContentPage
{
    private bool updating = true;

    public NotificationSettingsPage()
    {
        InitializeComponent();
        BackupInterval.ItemsSource = new[] { "Off", "Every 7 days", "Every 30 days" };
        AccessFrequency.ItemsSource = new[] { "3 days and 1 day before", "Daily in the last 10 days" };
        RecapDay.ItemsSource = Enum.GetNames<DayOfWeek>();
        var schedule = RecapReminders.Current;
        RecapDay.SelectedIndex = (int)schedule.Day;
        RecapTime.Time = schedule.Time.ToTimeSpan();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) window.Resumed += Resumed;
        LoadSwitches();
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= Resumed;
        base.OnDisappearing();
    }

    private void Resumed(object? sender, EventArgs e)
    {
        if (!updating) LoadSwitches();
    }

    private void LoadSwitches()
    {
        updating = true;
        bool allowed = ReminderPreferences.SystemAllowed;
        Master.IsToggled = allowed && ReminderPreferences.Enabled;
        Health.IsToggled = ReminderPreferences.Health;
        Starts.IsToggled = ReminderPreferences.Start;
        Ends.IsToggled = ReminderPreferences.End;
        Advance.IsToggled = ReminderPreferences.Advance;
        Pantry.IsToggled = PantryReminders.Enabled;
        bool pantryAccess = PremiumAccess.Allows(PremiumFeature.Pantry);
        bool fastingAccess = PremiumAccess.Allows(PremiumFeature.Fasting);
        bool progressAccess = PremiumAccess.Allows(PremiumFeature.Progress);
        PausedFeatures.IsVisible = Master.IsToggled && !pantryAccess && !fastingAccess;
        PausedFeatures.Text = "New fasts and pantry reminders are paused. " +
            (progressAccess ? "" : "Weekly recaps are paused. ") +
            "Your settings are saved. End alerts for a fast already in progress can still arrive.";
        var frequency = AccessReminders.Frequency;
        bool accessOn = frequency != AccessReminderFrequency.Off;
        bool upcoming = PremiumAccess.Current.NextChange != null;
        AccessPanel.IsVisible = PremiumAccess.Staged && (accessOn || upcoming);
        AccessEnabled.IsToggled = accessOn;
        AccessEnabled.IsEnabled = accessOn || Master.IsToggled && upcoming;
        AccessFrequency.SelectedIndex = frequency == AccessReminderFrequency.Daily ? 1 : 0;
        AccessFrequency.IsVisible = accessOn;
        AccessFrequency.IsEnabled = Master.IsToggled && upcoming;
        AccessStatus.Text = !upcoming ? "No upcoming access changes."
            : !Master.IsToggled ? "Turn on Notifications above to receive reminders."
            : !accessOn ? "Off · Turn on for reminders 3 days and 1 day before each change."
            : !AccessReminders.Allowed ? "Access reminders are blocked in Android settings."
            : "Around 10 a.m. local time. Android may delay delivery. Tap a reminder to review your access.";
        Recap.IsToggled = RecapReminders.Enabled;
        BackupInterval.SelectedIndex = BackupReminders.Days switch { 7 => 1, 30 => 2, _ => 0 };
        BackupInterval.IsEnabled = Master.IsToggled || BackupReminders.Days != 0;
        BackupStatus.Text = BackupReminders.Status;
        RecapOptions.IsVisible = Master.IsToggled && Recap.IsToggled && progressAccess;
        var recap = RecapReminders.Current;
        RecapStatus.Text = $"Saved · {recap.Day} at {recap.Time:t} local time";
        Categories.IsEnabled = PantryOptions.IsVisible = Master.IsToggled;
        Categories.Opacity = Master.IsToggled ? 1 : .55;
        bool blocked = Master.IsToggled && ((Health.IsToggled && !HealthReminders.Allowed)
            || (BackupReminders.Days != 0 && !BackupReminders.Allowed)
            || ((Starts.IsToggled || Advance.IsToggled || Ends.IsToggled) && !FastingReminders.Allowed)
            || (pantryAccess && Pantry.IsToggled && !PantryReminders.Allowed)
            || (AccessPanel.IsVisible && accessOn && upcoming && !AccessReminders.Allowed)
            || (progressAccess && Recap.IsToggled && !RecapReminders.Allowed));
        Status.Text = !allowed ? "Android notifications are off. Allow them on this device to receive reminders."
            : !Master.IsToggled ? "Reminders paused · choices saved"
            : blocked ? "Some reminders are blocked in Android notification settings."
            : "Android notifications allowed";
        SystemSettings.IsVisible = !allowed || blocked;
        TimingPanel.IsVisible = OperatingSystem.IsAndroidVersionAtLeast(31) && Master.IsToggled &&
            (Starts.IsToggled || Advance.IsToggled || Ends.IsToggled) && FastingReminders.Allowed;
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && TimingPanel.IsVisible &&
            Android.App.Application.Context.GetSystemService(Android.Content.Context.AlarmService) is Android.App.AlarmManager alarms)
            TimingStatus.Text = alarms.CanScheduleExactAlarms()
                ? "Precise alarms are allowed for fasting reminders."
                : "Android may delay reminders. For more precise timing, allow alarms and reminders for CalorieContext.";
        updating = false;
    }

    private async void Changed(object? sender, ToggledEventArgs e)
    {
        if (updating) return;
        updating = true;
        Content.IsEnabled = false;
        try
        {
            // Keep off switches and the end alerts for an in-progress fast
            // available even when no new fast or pantry alert may be started.
            if (e.Value && sender == Pantry && !await PremiumAccess.RequireAsync(this, PremiumFeature.Pantry)) return;
            if (e.Value && sender == Starts && !await PremiumAccess.RequireAsync(this, PremiumFeature.Fasting)) return;
            if (e.Value && sender == Recap && !await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
            if (sender == Master)
            {
                if (e.Value && !await HealthReminders.RequestAppAccessAsync()) return;
                ReminderPreferences.Enabled = e.Value;
                await ReminderPreferences.RefreshAllAsync();
            }
            else if (sender == Recap)
                await RecapReminders.SetAsync(e.Value, RecapReminders.Current);
            else if (sender == Pantry)
                await PantryReminders.SetAsync(e.Value, PantryReminders.Current);
            else if (sender == Health)
            {
                ReminderPreferences.Health = e.Value;
                await HealthReminders.RefreshAsync();
            }
            else
            {
                if (sender == Starts) ReminderPreferences.Start = e.Value;
                else if (sender == Advance) ReminderPreferences.Advance = e.Value;
                else if (sender == Ends)
                {
                    ReminderPreferences.Advance = Advance.IsToggled;
                    ReminderPreferences.End = e.Value;
                }
                await FastingReminders.RefreshAsync();
            }
        }
        catch (Exception error) when (error is PermissionException or Java.Lang.SecurityException or SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Notifications", "Check Android notification access and try again.", "OK");
        }
        finally
        {
            Content.IsEnabled = true;
            LoadSwitches();
        }
    }

    private async void AccessChanged(object? sender, ToggledEventArgs e)
    {
        if (updating) return;
        await UpdateAccessAsync(e.Value ? AccessReminderFrequency.TwoAlerts : AccessReminderFrequency.Off);
    }

    private async void AccessFrequencyChanged(object? sender, EventArgs e)
    {
        if (updating || !AccessEnabled.IsToggled || AccessFrequency.SelectedIndex < 0) return;
        await UpdateAccessAsync(AccessFrequency.SelectedIndex == 1 ? AccessReminderFrequency.Daily : AccessReminderFrequency.TwoAlerts);
    }

    private async Task UpdateAccessAsync(AccessReminderFrequency frequency)
    {
        if (!PremiumAccess.Staged || frequency == AccessReminders.Frequency) return;
        updating = true;
        AccessPanel.IsEnabled = false;
        try { await AccessReminders.SetAsync(frequency); }
        catch (Java.Lang.RuntimeException)
        {
            await DisplayAlertAsync("Access reminders", "Check Android notification access and try again.", "OK");
        }
        finally
        {
            AccessPanel.IsEnabled = true;
            LoadSwitches();
        }
    }

    private async void BackupChanged(object? sender, EventArgs e)
    {
        if (updating || BackupInterval.SelectedIndex < 0) return;
        int days = BackupInterval.SelectedIndex switch { 1 => 7, 2 => 30, _ => 0 };
        if (days == BackupReminders.Days) return;
        updating = true;
        Content.IsEnabled = false;
        try
        {
            if (days != 0 && !await PremiumAccess.RequireAsync(this, PremiumFeature.ExportAndroid)) return;
            await BackupReminders.SetAsync(days);
        }
        finally
        {
            Content.IsEnabled = true;
            LoadSwitches();
        }
    }

    private async void SaveRecapClicked(object? sender, EventArgs e)
    {
        if (updating || !Recap.IsToggled || RecapDay.SelectedIndex < 0 || RecapTime.Time is not TimeSpan time) return;
        updating = true;
        Content.IsEnabled = false;
        try
        {
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
            await RecapReminders.SetAsync(true, new((DayOfWeek)RecapDay.SelectedIndex, TimeOnly.FromTimeSpan(time)));
        }
        catch (Java.Lang.RuntimeException)
        {
            await DisplayAlertAsync("Weekly recap", "Check notification access and try again.", "OK");
        }
        finally
        {
            Content.IsEnabled = true;
            LoadSwitches();
        }
    }

    private void TestRecapClicked(object? sender, EventArgs e)
    {
        try
        {
            RecapStatus.Text = RecapReminders.Test() ? "Test sent. Tap the notification to open your recap." :
                "Check Android notification access.";
        }
        catch (Java.Lang.RuntimeException) { RecapStatus.Text = "Check Android notification access."; }
    }

    private async void TimingClicked(object? sender, EventArgs e)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || Platform.CurrentActivity is not { } activity) return;
        try
        {
            using var address = Android.Net.Uri.Parse($"package:{activity.PackageName}");
            using var intent = new Android.Content.Intent(Android.Provider.Settings.ActionRequestScheduleExactAlarm, address);
            activity.StartActivity(intent);
        }
        catch (Exception error) when (error is Android.Content.ActivityNotFoundException or Java.Lang.SecurityException)
        {
            await DisplayAlertAsync("Alarms & reminders",
                "Open Android Settings and look for Alarms & reminders under Special app access. Without access, alerts may arrive late.", "OK");
        }
    }

    private void SystemClicked(object? sender, EventArgs e)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && Platform.CurrentActivity is { } activity)
        {
            using var intent = new Android.Content.Intent(Android.Provider.Settings.ActionAppNotificationSettings);
            intent.PutExtra(Android.Provider.Settings.ExtraAppPackage, activity.PackageName);
            if (intent.ResolveActivity(activity.PackageManager!) is not null)
            {
                activity.StartActivity(intent);
                return;
            }
        }
        AppInfo.Current.ShowSettingsUI();
    }

    private async void PantryClicked(object? sender, EventArgs e)
    {
        if (await PremiumAccess.RequireAsync(this, PremiumFeature.Pantry))
            await Navigation.PushAsync(new PantryReminderPage());
    }
}
