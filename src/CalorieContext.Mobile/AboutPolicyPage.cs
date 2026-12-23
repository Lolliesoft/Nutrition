using System.IO.Compression;

namespace CalorieContext.Mobile;

internal enum AboutTopic { Disclaimer, Privacy, Terms, Licenses }

internal sealed class AboutPolicyPage : ContentPage
{
    private readonly VerticalStackLayout body = new()
    {
        Padding = new Thickness(18, 16, 18, 32), Spacing = 14, MaximumWidthRequest = 680
    };
    private bool opening;

    internal AboutPolicyPage(AboutTopic topic)
    {
        switch (topic)
        {
            case AboutTopic.Disclaimer: Disclaimer(); break;
            case AboutTopic.Privacy: Privacy(); break;
            case AboutTopic.Terms: Terms(); break;
            case AboutTopic.Licenses: Licenses(); break;
            default: throw new ArgumentOutOfRangeException(nameof(topic));
        }
        Content = new ScrollView { Content = body };
    }

    private void Disclaimer()
    {
        Title = "Health disclaimer";
        Heading("Using CalorieContext");
        Section("Personal tracking",
            "Use CalorieContext for personal tracking and general education. CalorieContext is not a medical device and does not diagnose, treat, cure, or prevent any medical condition.",
            "Consult a qualified healthcare professional for medical advice, diagnosis or treatment. Follow your care plan. Don’t change medication, fasting or prescribed nutrition limits based on this app alone.");
        Section("Check the package",
            "Food records, scanned labels, photo suggestions and portions can be incomplete or wrong. Verify serving sizes, ingredients and allergens on the current package. A missing alert does not mean a food is safe.");
        Section("Estimates and reminders",
            "Calorie targets and Health Advisor checks depend on your entries and the available data. Device readings can be delayed or missing. Reminders can be missed. Never rely on the app in an emergency.");
    }

    private void Privacy()
    {
        Title = "Privacy policy";
        Heading("Your data in CalorieContext");
        Section("On this device",
            "Chunky Corduroy Studios Inc. provides CalorieContext. You can keep a diary without creating an account or giving us an email address. Profile setup is optional.",
            "The app uses Android’s private app storage for your profile, diary, goals, recipes, scans, health records, medications, attachments and preferences. It uses these to calculate totals, show trends, personalize checks and provide the reminders you choose. Protect your device with a screen lock.");
        Section("Camera and photos",
            "You can scan packages, choose pictures or type a barcode. Barcode decoding, label recognition and food photo suggestions run on your device. Pictures you save with recipes can be included in backups.",
            "Google ML Kit processes label images and recognized text locally. It sends device and app information, usage and performance metrics to Google over HTTPS for diagnostics and improvement. These metrics exclude the label image and recognized text.");
        Section("Online food searches",
            "The app checks your saved foods and offline catalog first. Online lookup for unmatched barcodes is on by default. You can turn it off in Settings → Privacy and permissions. With it off, Search online requests a lookup for that code only.",
            "An online lookup sends the barcode to Open Food Facts and, if you have added a key, USDA FoodData Central. Camera images, diary entries and your health profile are excluded from these requests.",
            "Online USDA searches send your search terms or the selected food ID and your API key to USDA. Android secure storage holds your saved key. Remove it under Settings → USDA search.");
        Section("Recipe links and websites",
            "Importing a recipe link contacts that site and any sites it redirects to. Food services and websites you open can see the request, your IP address and technical details such as the app or browser version. Their own privacy policies apply.");
        Section("Health Connect", HealthPrivacyActivity.Policy);
        Section("Notifications and widgets",
            "You decide whether to enable reminders and home screen widgets. Other people may see reminders on a locked phone or values shown in a widget. Change notification settings or hide widget totals to limit what is visible.");
        Section("Backups and sharing",
            "Android backups can include your diary, health records, documents and photos. Choose a private location. Standard ZIPs are unencrypted. Protected backups (.ccbackup) need the original password. It cannot be reset. Recovery copies use the same protection as the backup you open. Encrypted diary transfer exchanges selected information with Windows.",
            "Check a file or report before you send it. Apps, shared folders and storage providers you choose may keep or sync copies. A connected diary folder can be checked for incoming updates. You choose what to import.");
        Section("Keeping and removing data",
            "Your local data stays on this device until you remove it. You can delete individual entries, clear app storage in Android settings or uninstall CalorieContext. Clearing storage or uninstalling removes the local diary. Save a private backup first if you want to keep it.",
            "Removing the app leaves original records in Health Connect, other apps and photos in your gallery. Delete exported files, backups and any copies held by storage providers separately. Contact the relevant service about its own data retention.");
        Section("Privacy questions",
            "Contact Chunky Corduroy Studios Inc. through the developer contact where you obtained CalorieContext. For a test build, contact the person who provided it. Please keep health information, backups, passphrases and API keys out of your message.");
        AddAction("Privacy and permissions", "PolicyPermissions", async () =>
        {
            if (Navigation.NavigationStack.SkipLast(1).LastOrDefault() is PrivacyPage) await Navigation.PopAsync();
            else await Navigation.PushAsync(new PrivacyPage());
        });
        WebLink("Google ML Kit privacy", "https://developers.google.com/ml-kit/terms");
    }

    private void Terms()
    {
        Title = "Terms of service";
        Heading("Using the app");
        Section("Personal use",
            "Chunky Corduroy Studios Inc. provides CalorieContext for personal nutrition and wellness tracking. Use the app for lawful purposes. Enter, import and share only information you have permission to use.");
        Section("Your records",
            "Review servings, targets, scanned values and imported information before relying on them. Keep your device, API keys, backups and transfer passphrases private. Check what a file contains before sharing it or replacing your diary.");
        Section("Health decisions",
            "Food estimates and reminders can be incomplete or inaccurate. Follow your healthcare professional’s guidance. Read the health disclaimer before using targets, fasting, medication reminders or Health Advisor checks.");
        Section("Third-party services",
            "Online food databases, websites, connected fitness apps and storage providers have their own terms and privacy practices. Their availability, compatibility and content can change. You can continue logging manually without online services.");
        Section("Content and licenses",
            "The app and its branding belong to their respective owners. Third-party software and data remain subject to their own licenses. If you redistribute material, keep the attribution and follow the terms that apply to it.");
        AddAction("Health disclaimer", "TermsHealth", () => Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Disclaimer)));
        AddAction("Licenses & food sources", "TermsSources", () => Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Licenses)));
    }

    private void Licenses()
    {
        Title = "Licenses & food sources";
        Heading("Food sources");
        Section("USDA FoodData Central",
            "U.S. Department of Agriculture, Agricultural Research Service. CalorieContext includes SR Legacy, Foundation Foods, the Food and Nutrient Database for Dietary Studies (FNDDS) and the Global Branded Food Products Database. Online branded searches can return newer records.");
        WebLink("FoodData Central", "https://fdc.nal.usda.gov/download-datasets/");
        Section("Health Canada",
            "Canadian Nutrient File, Health Canada, 2026. Contains information licensed under the Open Government Licence – Canada.");
        WebLink("Open Government Licence – Canada", "https://open.canada.ca/en/open-government-licence-canada/");
        Section("Open Food Facts",
            OpenFoodFactsClient.Attribution + ". Product information is contributed by the Open Food Facts community. Check the current package before logging.");
        WebLink("Open Database License 1.0", "https://opendatacommons.org/licenses/odbl/1-0/");
        Section("Other entries",
            "Your custom foods, label edits, recipes, imported files and manual entries may use different sources. Listing a provider does not imply endorsement.");
        Section("Software",
            "CalorieContext uses .NET MAUI and SQLite. ZXing.Net.Maui uses the MIT License. ZXing.Net, CameraX, ExifInterface, the AIY food classifier and LiteRT use the Apache License 2.0. Google ML Kit text recognition has separate terms.");
        Notice("Third-party notices", "third-party-notices.txt", "AboutNotices");
        Notice("Apache License 2.0", "apache-2.0.txt", "AboutApache");
        Notice("Android library notices", "META-INF/NOTICE.txt", "AboutAndroidNotices");
        WebLink("Google ML Kit terms", "https://developers.google.com/ml-kit/terms");
    }

    private void Heading(string title)
    {
        var label = new Label { Text = title, FontSize = 24, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level1);
        body.Add(label);
    }

    private void Section(string title, params string[] paragraphs)
    {
        var heading = new Label { Text = title, FontAttributes = FontAttributes.Bold, FontSize = 18 };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        var stack = new VerticalStackLayout { Spacing = 9, Children = { heading } };
        foreach (var text in paragraphs)
            stack.Add(new Label { Text = text });
        var card = new Border { Content = stack };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        body.Add(card);
    }

    private void AddAction(string label, string? id, Func<Task> action)
    {
        var button = new Button { Text = label, LineBreakMode = LineBreakMode.WordWrap };
        if (id is not null) button.AutomationId = id;
        button.SetDynamicResource(StyleProperty, "SecondaryButton");
        button.Clicked += async (_, _) =>
        {
            if (opening || Navigation.NavigationStack.LastOrDefault() != this) return;
            opening = true;
            try { await action(); }
            finally { opening = false; }
        };
        body.Add(button);
    }

    private void WebLink(string label, string url) => AddAction(label + " ↗", null, async () =>
    {
        try
        {
            if (await Browser.Default.OpenAsync(new Uri(url), BrowserLaunchMode.External)) return;
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or Android.Content.ActivityNotFoundException or InvalidOperationException) { }
        await DisplayAlertAsync(label, $"Open this address in a browser when available.\n\n{url}", "OK");
    });

    private void Notice(string title, string asset, string id) => AddAction(title, id, async () =>
    {
        string text;
        try
        {
            text = await Task.Run(async () =>
            {
                if (asset == "META-INF/NOTICE.txt")
                {
                    // Android's bundled library notice lives at the APK root, outside assets.
                    string apk = Android.App.Application.Context.ApplicationInfo?.SourceDir ?? throw new FileNotFoundException();
                    using var archive = ZipFile.OpenRead(apk);
                    var entry = archive.GetEntry(asset) ?? throw new FileNotFoundException();
                    using var reader = new StreamReader(entry.Open());
                    return await reader.ReadToEndAsync();
                }
                using var source = new StreamReader(await FileSystem.Current.OpenAppPackageFileAsync(asset));
                return await source.ReadToEndAsync();
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await DisplayAlertAsync(title, "The notice could not be read from this installation.", "OK");
            return;
        }
        if (Navigation.NavigationStack.LastOrDefault() != this) return;
        await Navigation.PushAsync(new ContentPage
        {
            Title = title,
            Content = new ScrollView { Content = new Label { Text = text.Trim(), FontSize = 14, Margin = new Thickness(18), LineBreakMode = LineBreakMode.CharacterWrap } }
        });
    });
}
