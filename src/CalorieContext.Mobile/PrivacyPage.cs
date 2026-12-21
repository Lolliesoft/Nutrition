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

        Section("Camera and photos",
            "Scan a barcode or a nutrition label, or use a food photo for suggestions. Recognition runs on your phone. You can also type a barcode or enter a food manually.");
        Section("Online tools",
            "Offline catalogs work without a connection. Online barcode searches send the code to Open Food Facts and, with your API key, USDA. Online USDA searches send your search terms. Check the automatic lookup switch on the barcode screen. Importing a recipe from a link contacts that website.");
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

        Section("Notifications and widgets",
            "Reminders can appear on your lock screen. Choose reminders under Settings → Notifications. Anyone who can see your home screen can see the totals you choose to show on a widget. Use the eye to hide them.");
        Section("Backups and sharing",
            "Android backup ZIP files are unencrypted and may include health records, documents and photos. Store them in a private folder. Review reports before sharing. For a protected diary exchange with Windows, choose Encrypted diary transfer.");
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
