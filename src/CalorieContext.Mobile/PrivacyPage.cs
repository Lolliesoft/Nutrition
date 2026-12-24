namespace CalorieContext.Mobile;

internal sealed class PrivacyPage : ContentPage
{
    private readonly AndroidHealthConnect healthProvider = new();
    private readonly Label cameraStatus = Status("PrivacyCameraStatus");
    private readonly Label healthStatus = Status("PrivacyHealthStatus");
    private readonly Label notificationStatus = Status("PrivacyNotificationStatus");
    private readonly Label healthDetails = new() { IsVisible = false };
    private readonly Button manageHealth = Secondary("Manage Health Connect permissions", "PrivacyManageHealth");

    internal PrivacyPage()
    {
        Title = "Privacy and permissions";
        var body = new VerticalStackLayout { Padding = new Thickness(18, 16, 18, 32), Spacing = 14, MaximumWidthRequest = 680 };
        var intro = new Label { Text = "Your diary lives on this device", FontSize = 23, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(intro, SemanticHeadingLevel.Level1);
        body.Add(intro);
        body.Add(new Label { Text = "No account needed. Manual food logging requires no optional permissions while diary editing is available. Opening this page grants no access." });
        var policy = new Button { Text = "Read privacy policy", AutomationId = "ReadPrivacyPolicy", LineBreakMode = LineBreakMode.WordWrap };
        policy.Clicked += async (_, _) =>
        {
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (Navigation.NavigationStack.SkipLast(1).LastOrDefault() is AboutPolicyPage)
                await Navigation.PopAsync();
            else await Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Privacy));
        };
        body.Add(policy);

        var camera = Section("Camera and photos",
            "Use the camera for barcodes, labels or food photos. You can also type a barcode or choose a picture. Recognition runs on your phone. For labels, Google ML Kit sends technical metrics and an installation identifier to Google.", cameraStatus);
        var settings = Secondary("Open Android app settings", "PrivacyAppSettings");
        settings.Clicked += (_, _) => AppInfo.Current.ShowSettingsUI();
        camera.Add(settings);
        var barcodes = Section("Barcode lookup",
            "Saved foods and the offline catalog are checked first. By default, unmatched codes go to Open Food Facts and, with your API key, USDA. Turn this off to search online only when you tap Search online.");
        var automatic = new Switch
        {
            AutomationId = "AutomaticBarcodeLookup", MinimumHeightRequest = 48,
            IsToggled = Preferences.Default.Get(BarcodeLookup.AutomaticKey, BarcodeLookup.AutomaticDefault)
        };
        automatic.SetDynamicResource(Switch.OnColorProperty, "Accent");
        SemanticProperties.SetDescription(automatic, "Look up unmatched barcodes online automatically");
        automatic.Toggled += (_, args) => Preferences.Default.Set(BarcodeLookup.AutomaticKey, args.Value);
        var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        row.Add(new Label { Text = "Look up unmatched barcodes online", FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center });
        row.Add(automatic, 1);
        barcodes.Add(row);
        Section("Medication and supplement scans",
            "Your own barcode links work offline. For an online search, confirm the product code and destination first. UPCs go to the US FDA and NIH, NDCs to the FDA, and DINs or NPNs to Health Canada. No package photos or diary entries are sent to these databases. The food barcode switch does not control this feature.");
        var online = Section("Online tools",
            "The barcode switch only controls automatic lookups. Online USDA searches send the query or food ID with your API key. Importing a recipe link contacts the website and any redirect sites.");
        online.Add(Open("Manage USDA key", "PrivacyUsdaKey", () => new UsdaApiKeyPage()));
        var health = Section("Health Connect",
            "Access is read-only. Review or withdraw permissions even if your trial has ended. Removing access leaves check-ins you already saved.", healthStatus);
        var expand = Secondary("Health Connect details", "PrivacyHealthDetails");
        expand.Clicked += (_, _) =>
        {
            healthDetails.IsVisible = !healthDetails.IsVisible;
            expand.Text = healthDetails.IsVisible ? "Hide Health Connect details" : "Health Connect details";
        };
        health.Add(manageHealth);
        health.Add(expand);
        health.Add(healthDetails);
        manageHealth.Clicked += async (_, _) =>
        {
            if (!healthProvider.Manage())
                await DisplayAlertAsync("Health Connect", "In Android Settings, open Health Connect and select CalorieContext to change access.", "OK");
        };

        var reminders = Section("Notifications and widgets",
            "Reminders can appear on your lock screen. Access reminders are off by default. Android can reschedule reminders after a restart. Precise alarms are optional for fasting. Tap the eye on a widget to hide totals from anyone viewing your home screen.", notificationStatus);
        reminders.Add(Open("Notification settings", "PrivacyNotifications", () => new NotificationSettingsPage()));
        Section("Backups and sharing",
            (PremiumAccess.Staged ? DiaryGuide.BackupAccess + " " : "") +
            "Android backups may include health records, documents and photos. Standard ZIPs and Windows diary exports (.json) are unencrypted. For protection choose a password for Android backups (.ccbackup) or use Encrypted diary transfer for Windows (.ccdiary). Backup reminders never upload files.");
        Content = new ScrollView { Content = body };

        Button Open(string title, string id, Func<Page> page)
        {
            var button = Secondary(title, id);
            button.Clicked += async (_, _) =>
            {
                if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PushAsync(page());
            };
            return button;
        }

        VerticalStackLayout Section(string title, string text, Label? status = null)
        {
            var heading = new Label { Text = title, FontAttributes = FontAttributes.Bold, FontSize = 18 };
            SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
            var items = new VerticalStackLayout { Spacing = 7, Children = { heading } };
            if (status != null) items.Add(status);
            items.Add(new Label { Text = text });
            var card = new Border { Content = items };
            card.SetDynamicResource(StyleProperty, "ReviewCard");
            body.Add(card);
            return items;
        }
    }

    private static Button Secondary(string text, string id)
    {
        var button = new Button { Text = text, AutomationId = id, LineBreakMode = LineBreakMode.WordWrap };
        button.SetDynamicResource(StyleProperty, "SecondaryButton");
        return button;
    }

    private static Label Status(string id)
    {
        var status = new Label { AutomationId = id, FontAttributes = FontAttributes.Bold };
        status.SetDynamicResource(Label.TextColorProperty, "Accent");
        return status;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) window.Resumed += Resumed;
        RefreshAccess();
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= Resumed;
        base.OnDisappearing();
    }

    private void Resumed(object? sender, EventArgs e) => RefreshAccess();

    // Inspect permission grants only. Privacy controls are also available before setup
    // and after the trial, without opening a diary or reading any Health Connect records.
    private void RefreshAccess()
    {
        cameraStatus.Text = Android.App.Application.Context.CheckSelfPermission(Android.Manifest.Permission.Camera)
            == Android.Content.PM.Permission.Granted ? "Camera allowed" : "Camera access off";
        notificationStatus.Text = !ReminderPreferences.SystemAllowed ? "Notifications blocked by Android"
            : ReminderPreferences.Enabled ? "Notifications allowed" : "Reminders paused in CalorieContext";
        manageHealth.IsVisible = healthProvider.Available;
        healthDetails.Text = HealthPrivacyActivity.Policy;
        if (!manageHealth.IsVisible)
        {
            healthStatus.Text = healthProvider.UnavailableMessage;
            return;
        }
        var allowed = HealthMeasureInfo.All.Where(healthProvider.Allowed).Select(type => type.Name).ToList();
        if (healthProvider.CanReadWorkouts) allowed.Add("Exercise sessions");
        healthStatus.Text = allowed.Count == 0 ? "No read access"
            : $"{allowed.Count} of {HealthMeasureInfo.All.Length + 1} permissions allowed";
        if (allowed.Count > 0)
            healthDetails.Text = $"Allowed on this device\n{string.Join(" · ", allowed)}\n\n{HealthPrivacyActivity.Policy}";
    }
}
