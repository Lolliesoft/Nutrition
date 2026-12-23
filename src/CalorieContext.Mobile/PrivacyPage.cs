namespace CalorieContext.Mobile;

internal sealed class PrivacyPage : ContentPage
{
    internal PrivacyPage()
    {
        Title = "Privacy and permissions";
        var body = new VerticalStackLayout { Padding = new Thickness(18, 16, 18, 32), Spacing = 14 };
        var intro = new Label { Text = "Your diary lives on this device", FontSize = 23, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(intro, SemanticHeadingLevel.Level1);
        body.Add(intro);
        body.Add(new Label { Text = "You can log food without an account. Camera access, notifications and Health Connect are optional." });
        var policy = new Button { Text = "Read privacy policy", AutomationId = "ReadPrivacyPolicy", LineBreakMode = LineBreakMode.WordWrap };
        policy.Clicked += async (_, _) =>
        {
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            if (Navigation.NavigationStack.SkipLast(1).LastOrDefault() is AboutPolicyPage)
                await Navigation.PopAsync();
            else await Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Privacy));
        };
        body.Add(policy);

        Section("Camera and photos",
            "Recognition runs on your phone. Google ML Kit sends technical usage and performance data to Google for label recognition. You can also type a barcode or enter a food manually.");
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
        Section("Online tools",
            "Online USDA searches send your search terms. Importing a recipe from a link contacts that website.");
        var health = Section("Health Connect",
            "Choose what to share under Health → Health Connect. Access is read-only. Removing access leaves check-ins you already saved in your diary.");
        var details = new Label { Text = HealthPrivacyActivity.Policy, IsVisible = false };
        var expand = new Button { Text = "Health Connect details", AutomationId = "PrivacyHealthDetails" };
        expand.SetDynamicResource(StyleProperty, "SecondaryButton");
        expand.Clicked += (_, _) =>
        {
            details.IsVisible = !details.IsVisible;
            expand.Text = details.IsVisible ? "Hide Health Connect details" : "Health Connect details";
        };
        health.Add(expand);
        health.Add(details);
        var permissions = new Button { Text = "Manage Health Connect permissions", AutomationId = "PrivacyManageHealth",
            LineBreakMode = LineBreakMode.WordWrap };
        permissions.SetDynamicResource(StyleProperty, "SecondaryButton");
        permissions.Clicked += async (_, _) =>
        {
            if (!HealthPlatform.CreateConnection().Provider.Manage())
                await DisplayAlertAsync("Health Connect", "In Android Settings, open Health Connect and select CalorieContext to change access.", "OK");
        };
        health.Add(permissions);

        Section("Notifications and widgets",
            "Reminders can appear on your lock screen. Choose reminders under Settings → Notifications. Anyone who can see your home screen can see the totals you choose to show on a widget. Use the eye to hide them.");
        Section("Backups and sharing",
            "Android backups may include health records, documents and photos. A standard ZIP is unencrypted. Choose password protection for a .ccbackup file and keep the password separately. Backup reminders never upload files. Review reports before sharing. For Windows, choose Encrypted diary transfer.");
        var settings = new Button { Text = "Open Android app settings", AutomationId = "PrivacyAppSettings" };
        settings.Clicked += (_, _) => AppInfo.Current.ShowSettingsUI();
        body.Add(settings);
        Content = new ScrollView { Content = body };

        VerticalStackLayout Section(string title, string text)
        {
            var heading = new Label { Text = title, FontAttributes = FontAttributes.Bold, FontSize = 18 };
            SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
            var items = new VerticalStackLayout { Spacing = 7, Children = { heading, new Label { Text = text } } };
            var card = new Border { Content = items };
            card.SetDynamicResource(StyleProperty, "ReviewCard");
            body.Add(card);
            return items;
        }
    }
}
