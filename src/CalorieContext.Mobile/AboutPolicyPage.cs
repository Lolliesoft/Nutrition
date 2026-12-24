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
        Section("Calories and progress",
            "Targets, workout calories and weight projections are estimates. Activity readings can overlap or arrive late. Check the selected source and what your daily target already covers before turning on a calorie adjustment.");
        Section("Health Advisor and reminders",
            "Health Advisor highlights patterns in the records you enter. It can miss information and cannot establish why something changed. Confirm readings with the original source. Reminders may arrive late or be missed. Never rely on the app in an emergency.");
    }

    private void Privacy()
    {
        Title = "Privacy policy";
        Heading("Your data in CalorieContext");
        Section("On this device",
            "Chunky Corduroy Studios Inc. provides CalorieContext. You can keep a diary without creating an account or giving us an email address. Profile setup is optional.",
            "The app uses Android’s private app storage for your profile, diary, goals, recipes, scans, health records, medications, attachments and preferences. It uses these to calculate totals, show trends, personalize checks and provide the reminders you choose. Protect your device with a screen lock.");
        AddAction("Privacy and permissions", "PolicyPermissions", async () =>
        {
            if (Navigation.NavigationStack.SkipLast(1).LastOrDefault() is PrivacyPage) await Navigation.PopAsync();
            else await Navigation.PushAsync(new PrivacyPage());
        });
        Section("Premium access", PremiumAccess.Current.Mode == PremiumMode.Unlocked
            ? "This edition includes all features. It does not start a trial or collect payment details."
            : "CalorieContext stores the trial start time and the furthest trial day reached on this device to determine your access. The trial is separate from your diary, so restoring a diary does not restore or extend trial access. This version does not collect payment details.");
        Section("Camera and photos",
            "Use your camera, choose an individual image with the Android file picker or type a barcode. Barcode decoding, label recognition and food photo suggestions run on your device. Photos you save with recipes can be included in backups.",
            "For label recognition, Google ML Kit sends diagnostics and usage metrics to Google over HTTPS. Examples include an installation identifier, device model, app version, image dimensions, processing time and errors. Google uses these to maintain and improve ML Kit and detect misuse. The label image and recognized text stay on your device during recognition.");
        WebLink("Google ML Kit privacy", "https://developers.google.com/ml-kit/terms");
        Section("Medication and supplement lookups",
            "Saved barcode links are stored with your diary and included in Android backups. Scan a printed number or type it in. Before an online lookup, review which service will receive the code. It can identify a specific product.",
            "Health Canada supplies DIN and NPN records. US searches use the FDA’s National Drug Code Directory and the NIH Dietary Supplement Label Database. These services receive the code and connection information such as your IP address. Only product identifiers are used for follow-up requests.",
            "Listings may be incomplete or outdated. Check the exact product, form and strength against the current package before saving. Scanning never chooses a dose or records taking it.");
        WebLink("Health Canada drug products", "https://health-products.canada.ca/dpd-bdpp/search?lang=eng");
        WebLink("Health Canada natural products", "https://health-products.canada.ca/lnhpd-bdpsnh/?lang=eng");
        WebLink("US FDA National Drug Code Directory", "https://open.fda.gov/apis/drug/ndc/");
        WebLink("NIH Dietary Supplement Label Database", "https://dsld.od.nih.gov/");
        Section("Online food searches",
            "The app checks your saved foods and offline catalog first. Online lookup for unmatched barcodes is on by default. You can turn it off in Settings → Privacy and permissions. With it off, Search online requests a lookup for that code only.",
            "An online lookup sends the barcode to Open Food Facts and, if you have added a key, USDA FoodData Central. Camera images, diary entries and your health profile are excluded from these requests.",
            "Online USDA searches send your search terms or the selected food ID and your API key to USDA. Android secure storage holds your saved key. Remove it under Settings → USDA search. CalorieContext uses HTTPS for these searches and barcode lookups.");
        Section("Recipe links and websites",
            "Importing a recipe link contacts that site and any sites it redirects to. Food services and websites you open can see the request, your IP address and technical details such as the app or browser version. Their own privacy policies apply.");
        Section("Health Connect", HealthPrivacyActivity.Policy);
        Section("Notifications and widgets",
            "You decide whether to enable reminders and home screen widgets. Other people may see reminders on a locked phone or values shown in a widget. Change notification settings or hide widget totals to limit what is visible.",
            "Android lets the app reschedule reminders after a restart. Optional precise alarms help time fasting reminders. Backup reminders use the date of your last verified export on this device. They do not create or upload backups.");
        Section("Backups and sharing",
            "Android backups can include your diary, health records, documents and photos. Choose a private location. Standard ZIPs are unencrypted. Protected backups (.ccbackup) need the original password. It cannot be reset. A recovery copy made before replacing your Android diary uses the same protection as the backup you open.",
            "Export diary to Windows creates an unencrypted food diary (.json). Encrypted diary transfer (.ccdiary) uses a passphrase and can also include notes, check-ins and other selected data. Check a file or report before sending it.",
            "Storage providers and other apps you choose may keep or sync copies. If you connect a shared diary folder, CalorieContext remembers the folder and can check it for incoming updates. You choose what to import.");
        Section("Keeping and removing data",
            "Your local diary stays on this device when the trial ends. You can delete individual entries. Clearing app storage in Android settings or uninstalling CalorieContext removes the local diary and app preferences. Save any records you want to keep first.",
            "Removing the app leaves original records in Health Connect, other apps and photos in your gallery. Delete exported files, backups and any copies held by storage providers separately. Contact the relevant service about its own data retention.");
        Section("Privacy questions",
            "Contact Chunky Corduroy Studios Inc. through the developer contact where you obtained CalorieContext. For a test build, contact the person who provided it. Please keep health information, backups, passphrases and API keys out of your message.");
    }

    private void Terms()
    {
        Title = "Terms of service";
        Heading("Using the app");
        Section("Personal use",
            "Chunky Corduroy Studios Inc. provides CalorieContext for personal nutrition and wellness tracking. Use the app for lawful purposes. Enter, import and share only information you have permission to use.");
        if (PremiumAccess.Current.Mode == PremiumMode.Unlocked)
            Section("Included features", "This edition includes all features without a trial or payment.");
        else
            Section("Trial and free access",
                $"Your {LocalTrial.Days}-day trial begins when you first open the app. No payment details are required and there is no automatic charge. You can check the end time under Settings → CalorieContext Premium.",
                "The trial includes Health, saved meals, meal plans, recipes, pantry, shopping lists, fasting and Windows backup restore. These features require Premium after the trial ends. Importing or exporting a full Android backup requires Premium from day one.",
                "Your diary stays on this device. Barcode scanning, food search, basic food logging and activity check-ins stay free. Purchases are unavailable in this version.");
        Section("Your records",
            "Review servings, targets, scanned values and imported information before relying on them. Keep your device, API keys, backups and transfer passphrases private. Check what a file contains before sharing it or replacing your diary.");
        Section("Health decisions",
            "Food estimates and reminders can be incomplete or inaccurate. Follow your healthcare professional’s guidance. Read the health disclaimer before using targets, fasting, medication reminders or Health Advisor checks.");
        Section("Third-party services",
            "Online food databases, websites, connected fitness apps and storage providers have their own terms and privacy practices. Their availability, compatibility and content can change. You can continue logging manually without online services.");
        Section("Content and licenses",
            "The app and its branding belong to their respective owners. Third-party software and data remain subject to their own licenses. If you redistribute material, keep the attribution and follow the terms that apply to it.");
        AddAction("Health disclaimer", "TermsHealth", () => Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Disclaimer)));
        AddAction("Privacy policy", "TermsPrivacy", () => Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Privacy)));
        AddAction("Licenses & food sources", "TermsSources", () => Navigation.PushAsync(new AboutPolicyPage(AboutTopic.Licenses)));
    }

    private void Licenses()
    {
        Title = "Licenses & food sources";
        Heading("Food sources");
        Section("USDA FoodData Central",
            "U.S. Department of Agriculture, Agricultural Research Service. CalorieContext includes SR Legacy, Foundation Foods, the Food and Nutrient Database for Dietary Studies (FNDDS) and the Global Branded Food Products Database under CC0 1.0. Online branded searches can return newer records.");
        WebLink("FoodData Central", "https://fdc.nal.usda.gov/download-datasets/");
        Section("Health Canada",
            "Canadian Nutrient File, Health Canada, 2026. Contains information licensed under the Open Government Licence – Canada.");
        WebLink("Open Government Licence – Canada", "https://open.canada.ca/en/open-government-licence-canada/");
        Section("Open Food Facts",
            OpenFoodFactsClient.Attribution + ". Product information is contributed by the Open Food Facts community. Check the current package before logging.");
        WebLink("Open Food Facts", "https://world.openfoodfacts.org/");
        WebLink("Open Database License 1.0", "https://opendatacommons.org/licenses/odbl/1-0/");
        WebLink("Database Contents License 1.0", "https://opendatacommons.org/licenses/dbcl/1-0/");
        Section("Other entries",
            "Your custom foods, label edits, recipes, imported files and manual entries may use different sources. Listing a provider does not imply endorsement.");
        Section("Activity estimates",
            "The 2024 Adult Compendium of Physical Activities supplies the activity codes and metabolic equivalent (MET) values for workout estimates. CalorieContext uses short activity labels and subtracts resting energy when estimating active calories.");
        WebLink("Compendium of Physical Activities", "https://pacompendium.com/");
        Section("Software",
            "CalorieContext uses .NET MAUI, Microsoft.Data.Sqlite and ZXing.Net.Maui under the MIT License. SQLitePCLRaw, ZXing.Net, CameraX, ExifInterface, the AIY food classifier and LiteRT use the Apache License 2.0. Google ML Kit text recognition has separate terms.",
            "The notices below are available offline. Links marked ↗ open in your browser.");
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
