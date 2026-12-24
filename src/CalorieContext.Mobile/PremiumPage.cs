using Microsoft.Maui.Controls.Shapes;
using static CalorieContext.Mobile.PremiumPricing;

namespace CalorieContext.Mobile;

internal sealed class PremiumPage : ContentPage
{
    private enum Panel { Access, Plans }

    private static string LocalDate(DateTimeOffset? time) => time?.ToLocalTime() is { } local
        ? $"{local:MMM d, yyyy} · {local:t}" : "Unavailable";

    private readonly Label status = new() { AutomationId = "PremiumStatus", FontSize = 14, TextColor = Colors.White };
    private readonly ScrollView scroll = new();
    private readonly VerticalStackLayout body = new() { Spacing = 10 };
    private readonly Button access, plans;
    private PremiumFeature? feature;
    private IDispatcherTimer? refresh;
    private Panel panel;
    private PremiumStatus displayed;

    internal PremiumPage(PremiumFeature? feature = null)
    {
        Title = "Premium";
        this.feature = feature;
        var current = PremiumAccess.Current;
        access = Link("My access", "PremiumAccessTab", () => { this.feature = null; Show(Panel.Access); });
        plans = Link("Plans", "PremiumPlansTab", () => { this.feature = null; Show(Panel.Plans); });
        var tabs = Pair(access, plans);
        var strip = new Border
        {
            Content = tabs, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 15 }, Padding = 4
        };
        strip.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        var content = new VerticalStackLayout
        {
            Spacing = 12, Padding = new Thickness(15, 8, 15, 24), Children = { strip, body }
        };
        scroll.Content = new VerticalStackLayout { MaximumWidthRequest = 580, Children = { Banner(), content } };
        Content = scroll;
        Show(feature.HasValue && !current.Allows(feature.Value) ? Panel.Plans : Panel.Access);
    }

    private Grid Banner()
    {
        var header = new Grid { MinimumHeightRequest = 140, ColumnDefinitions = [new(new GridLength(3, GridUnitType.Star)), new(new GridLength(2, GridUnitType.Star))] };
        var illustration = PremiumBowl.Create();
        header.Add(illustration);
        Grid.SetColumnSpan(illustration, 2);
        var brand = Text("CalorieContext", 16, true);
        var name = Text("Premium", 32, true);
        SemanticProperties.SetHeadingLevel(name, SemanticHeadingLevel.Level1);
        brand.TextColor = name.TextColor = Colors.White;
        header.Add(new VerticalStackLayout
        {
            Padding = new Thickness(18, 14, 0, 28), Spacing = 2, VerticalOptions = LayoutOptions.Center,
            Children = { brand, name, status }
        });
        return header;
    }

    private void Show(Panel next)
    {
        var current = PremiumAccess.Current;
        displayed = current;
        panel = next;
        status.Text = current.Heading;
        plans.Text = current.IsPaid ? "Membership" : "Plans";
        Highlight(access, next == Panel.Access);
        Highlight(plans, next == Panel.Plans);
        body.Clear();
        if (next == Panel.Access) MyAccess(current);
        else if (current.IsPaid) Membership(current);
        else Plans(current);
        if (scroll.Handler != null) _ = scroll.ScrollToAsync(0, 0, false);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) window.Resumed += RefreshAccess;
        refresh = Dispatcher.CreateTimer();
        refresh.Interval = TimeSpan.FromSeconds(30);
        refresh.Tick += RefreshAccess;
        refresh.Start();
        RefreshAccess(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= RefreshAccess;
        if (refresh != null)
        {
            refresh.Stop();
            refresh.Tick -= RefreshAccess;
            refresh = null;
        }
        base.OnDisappearing();
    }

    private void RefreshAccess(object? sender, EventArgs e)
    {
        if (displayed != PremiumAccess.Current) Show(panel);
    }

    private void MyAccess(PremiumStatus current)
    {
        var (title, detail) = current.Mode switch
        {
            PremiumMode.Unlocked => ("Full access", "All features are included in this edition. No subscription is needed."),
            PremiumMode.Active => ($"{current.Plan} membership", $"Your next renewal is {LocalDate(current.PaidUntil)}."),
            PremiumMode.Canceled => ("Renewal is off", $"You keep all features until {LocalDate(current.PaidUntil)}."),
            PremiumMode.Trial => ("Your 10-day trial", TrialEnd(current)),
            PremiumMode.LastDay => ("Last day of your trial", TrialEnd(current)),
            PremiumMode.Expired => ("Membership ended", $"Your paid period ended {LocalDate(current.PaidUntil)}. " + RemainingAccess(current)),
            _ => (current.Allows(PremiumFeature.Diary) ? "Your trial has ended" : "Your history is still here", RemainingAccess(current))
        };
        Intro(title, detail);
        if (current.IsTrial)
        {
            var days = new Grid { ColumnSpacing = 4, Margin = new Thickness(0, 0, 0, 4) };
            for (int i = 0; i < LocalTrial.Days; i++)
            {
                days.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                var mark = new BoxView { HeightRequest = 5, CornerRadius = 3 };
                mark.SetDynamicResource(BoxView.ColorProperty, i < current.TrialDay ? "Accent" : "Divider");
                days.Add(mark, i);
            }
            AutomationProperties.SetExcludedWithChildren(days, true);
            body.Add(days);
        }
        if (!current.FullAccess && current.TrialEnds.HasValue)
        {
            var timeline = new VerticalStackLayout { Padding = new Thickness(0, 10), Spacing = 6 };
            foreach (var change in AccessChange.All)
            {
                bool past = current.TrialDay >= change.LockDay;
                bool next = current.NextChange == change;
                string when = past ? "Premium now" : LocalDate(current.ChangeTime(change));
                var label = Text($"Day {change.LockDay} · {change.Title}", 15, true);
                if (next) label.SetDynamicResource(Label.TextColorProperty, "Accent");
                if (timeline.Children.Count > 0) label.Margin = new Thickness(0, 7, 0, 0);
                timeline.Add(label);
                timeline.Add(Caption(when));
                if (next) timeline.Add(Text(change.Description, 14));
            }
            body.Add(Card(timeline));
        }
        if (current.Mode != PremiumMode.Unlocked)
            body.Add(Link(current.IsPaid ? "Membership details" : "See Premium plans", "PremiumSeePlans", () => Show(Panel.Plans)));
        if (current.NextChange != null)
        {
            var reminders = Link("Access reminders", "PremiumReminders", secondary: true);
            reminders.Clicked += async (_, _) =>
            {
                if (Navigation.NavigationStack.LastOrDefault() == this)
                    await Navigation.PushAsync(new NotificationSettingsPage());
            };
            body.Add(reminders);
        }
        var list = new VerticalStackLayout();
        Row(Icon(AppGlyph.Diary), "Read diary history");
        foreach (var item in Enum.GetValues<PremiumFeature>())
        {
            View icon = item switch
            {
                PremiumFeature.Health => Icon(AppGlyph.Health),
                PremiumFeature.Diary => Icon(AppGlyph.Diary),
                PremiumFeature.Barcode or PremiumFeature.MedicationScanner => Icon(AppGlyph.Barcode),
                PremiumFeature.Activity => Icon(AppGlyph.Steps),
                PremiumFeature.Transfer => Icon(AppGlyph.Copy),
                PremiumFeature.Meals => Icon(AppGlyph.Bookmark),
                PremiumFeature.Recipes => Icon(AppGlyph.Recipes),
                PremiumFeature.Pantry => Icon(AppGlyph.Pantry),
                PremiumFeature.Shopping => Icon(AppGlyph.Basket),
                PremiumFeature.Fasting => Icon(AppGlyph.Clock),
                PremiumFeature.ExportAndroid => new PremiumIcon(PremiumMark.Export),
                PremiumFeature.ImportAndroid => new PremiumIcon(PremiumMark.Import),
                PremiumFeature.RestoreWindows => new PremiumIcon(PremiumMark.Desktop),
                _ => Icon(AppGlyph.Information)
            };
            Row(icon, item.Name(), item);
        }
        body.Add(Card(list));

        void Row(View glyph, string text, PremiumFeature? item = null)
        {
            bool locked = item.HasValue && !current.Allows(item.Value);
            string tag = locked ? "Premium" : item.HasValue && !current.FullAccess
                ? $"Through day {item.Value.LockDay() - 1}" : "Included";
            var row = new Grid
            {
                MinimumHeightRequest = 50, ColumnSpacing = 8,
                ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)]
            };
            var label = Text(text, 14);
            label.Margin = new Thickness(0, 8);
            var badge = Text(tag, 12, true);
            badge.SetDynamicResource(Label.TextColorProperty, locked ? "Accent" : "MealProteinText");
            row.Add(glyph);
            row.Add(label, 1);
            row.Add(new PremiumIcon(locked ? PremiumMark.Lock : PremiumMark.Check, 17), 2);
            row.Add(badge, 3);
            if (locked)
            {
                var button = Overlay(row, $"Upgrade{item}", () => { feature = item; Show(Panel.Plans); });
                SemanticProperties.SetDescription(button, $"{text} requires Premium. View plans.");
            }
            AddRow(list, row);
        }
    }

    private static string RemainingAccess(PremiumStatus current) =>
        current.Allows(PremiumFeature.Diary)
            ? "You can log food and restore Windows backups through day 100. Backups and transfers from Android require Premium."
            : "Read your saved diary entries here. Editing, backups, exports and transfers require Premium.";

    private static string TrialEnd(PremiumStatus current) =>
        $"Ends {LocalDate(current.TrialEnds)}. No automatic charge. You can restore Windows backups through day 100. Android backups and transfers require Premium from day one.";

    private static string FeatureDescription(PremiumFeature item) => item switch
    {
        PremiumFeature.Progress => "Explore your charts, goals, weekly reviews and reports.",
        PremiumFeature.Barcode => "Scan food barcodes or enter a package code for lookup.",
        PremiumFeature.MedicationScanner => "Look up a medication or supplement from its package.",
        PremiumFeature.Activity => "Record workouts and add activities to your check-ins.",
        PremiumFeature.Diary => "Keep adding to your diary and editing entries. Your history stays available to read.",
        PremiumFeature.Transfer => "Export diary entries to Windows or exchange data between devices.",
        PremiumFeature.Health => "Use Health Advisor, record measurements and review Health Connect readings.",
        PremiumFeature.Meals => "Save a meal to use again or plan your week before logging it.",
        PremiumFeature.Recipes => "Create or import recipes and see nutrition per serving.",
        PremiumFeature.Pantry => "Track what you have on hand before you shop.",
        PremiumFeature.Shopping => "Build a shopping list from your meal plan and pantry.",
        PremiumFeature.Fasting => "Set a schedule or start a timer manually.",
        PremiumFeature.ExportAndroid => "Save your diary and settings with optional password protection.",
        PremiumFeature.ImportAndroid => "Review an Android backup before restoring it to this device.",
        PremiumFeature.RestoreWindows => "Review a backup from CalorieContext for Windows before importing it.",
        _ => throw new ArgumentOutOfRangeException(nameof(item))
    };

    private void Plans(PremiumStatus current)
    {
        if (feature is { } item && !current.Allows(item))
        {
            Intro(item.Name(), FeatureDescription(item) + (current.IsTrial
                ? " This requires Premium even during the trial. You can still restore a Windows backup."
                : " This requires Premium."));
        }
        else
        {
            Intro("Premium plans", current.IsTrial ? TrialEnd(current) : current.Mode == PremiumMode.Unlocked
                ? "This edition already includes every Premium feature." : RemainingAccess(current));
        }

        if (!current.FullAccess) ComparePlans(current.MonthlyOffer);
        Benefit(AppGlyph.Copy, "Backups, restores and transfers");
        Benefit(AppGlyph.Health, "Progress, Health, activities and fasting");
        Benefit(AppGlyph.Barcode, "Food and medication barcode scanning");
        Benefit(AppGlyph.Recipes, "Meal planning, recipes, pantry and shopping");

        var leave = Link(feature.HasValue ? "Go back" : "View my access", "PremiumKeepAccess");
        leave.Clicked += async (_, _) =>
        {
            if (!feature.HasValue) { Show(Panel.Access); return; }
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            leave.IsEnabled = false;
            try { await Navigation.PopAsync(); }
            finally { leave.IsEnabled = true; }
        };
        body.Add(leave);
        PolicyLinks();
    }

    // Compare the planned terms without granting access or initiating a transaction.
    private void ComparePlans(bool offer)
    {
        decimal monthly = offer ? Offer : Regular;
        var annualChoice = Link($"Annual · {Usd(Annual)} / year\nSave {Saving(Annual, Regular * 12)}% vs. regular monthly", "CompareAnnual");
        string monthlyText = offer
            ? $"Monthly offer · {Usd(Offer)} / month\nSave {Saving(Offer, Regular)}% vs. {Usd(Regular)}"
            : $"Monthly · {Usd(Regular)} / month";
        var monthlyChoice = Link(monthlyText, "CompareMonthly");
        var total = Text("", 16, true);
        var terms = Caption("");
        var details = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(0, 10), Children = { total, terms } };
        annualChoice.Clicked += (_, _) => Choose(true);
        monthlyChoice.Clicked += (_, _) => Choose(false);
        body.Add(Caption("Compare planned prices in USD. Purchases are unavailable in this build."));
        body.Add(annualChoice);
        body.Add(monthlyChoice);
        body.Add(Card(details));
        body.Add(Caption($"Annual saves {Usd(Regular * 12 - Annual)} vs. 12 months at {Usd(Regular)}." +
            (offer ? $" That’s {Saving(Annual, Offer * 12)}% less than 12 months at {Usd(Offer)}." : "")));
        Choose(true);

        void Choose(bool annual)
        {
            Select(annualChoice, annual);
            Select(monthlyChoice, !annual);
            total.Text = annual ? $"Annual · {Usd(Annual)} billed yearly" : $"Monthly · {Usd(monthly)} billed monthly";
            terms.Text = (annual ? $"About {Usd(Annual / 12)} per month. " :
                offer ? $"Keep the {Usd(Offer)} rate while subscribed. " : "") +
                "The plan would renew automatically until canceled through Google Play.";
        }

        static void Select(Button choice, bool selected)
        {
            choice.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            choice.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(choice, selected ? choice.Text + ", selected" : choice.Text);
        }
    }

    private void Membership(PremiumStatus current)
    {
        bool canceled = current.Mode == PremiumMode.Canceled;
        Intro(canceled ? "Renewal is off" : "Premium is active", canceled
            ? "You keep all features through the paid period. Your diary stays saved after your membership ends."
            : "All features are available, including backups and restores.");
        body.Add(Details(("Plan", current.Plan.ToString()),
            (canceled ? "Access ends" : "Next renewal", LocalDate(current.PaidUntil)), ("Automatic renewal", canceled ? "Off" : "On")));
        body.Add(Link("View my access", "PremiumViewAccess", () => Show(Panel.Access), true));
        PolicyLinks();
    }

    private void PolicyLinks()
    {
        Button Policy(string text, AboutTopic topic)
        {
            var button = Link(text, $"Premium{topic}", secondary: true);
            button.Clicked += async (_, _) =>
            {
                if (Navigation.NavigationStack.LastOrDefault() == this)
                    await Navigation.PushAsync(new AboutPolicyPage(topic));
            };
            return button;
        }

        body.Add(Pair(Policy("Terms of use", AboutTopic.Terms), Policy("Privacy policy", AboutTopic.Privacy)));
    }

    private void Intro(string title, string subtitle)
    {
        var heading = Text(title, 20, true);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        body.Add(heading);
        body.Add(Caption(subtitle));
    }

    private void Benefit(AppGlyph glyph, string name)
    {
        var row = new Grid { ColumnSpacing = 10, ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        row.Add(Icon(glyph));
        row.Add(Text(name, 14), 1);
        body.Add(row);
    }

    private static Border Details(params (string Label, string Value)[] items)
    {
        var list = new VerticalStackLayout();
        foreach (var (name, value) in items)
        {
            var right = Text(value, 14, true);
            right.HorizontalTextAlignment = TextAlignment.End;
            var pair = Pair(Text(name, 14), right);
            pair.Padding = new Thickness(0, 10);
            pair.MinimumHeightRequest = 46;
            AddRow(list, pair);
        }
        return Card(list);
    }

    private static void AddRow(VerticalStackLayout list, Grid row)
    {
        if (list.Children.Count != 0)
        {
            var rule = new BoxView { HeightRequest = 1 };
            rule.SetDynamicResource(BoxView.ColorProperty, "Divider");
            list.Add(rule);
        }
        list.Add(row);
    }

    private static Grid Pair(View left, View right)
    {
        var pair = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 6 };
        pair.Add(left);
        pair.Add(right, 1);
        return pair;
    }

    private static Border Card(View content)
    {
        var card = new Border { Content = content, Padding = new Thickness(12, 2) };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        return card;
    }

    private static GlyphView Icon(AppGlyph glyph)
    {
        var icon = new GlyphView { Symbol = glyph, WidthRequest = 21, HeightRequest = 21, VerticalOptions = LayoutOptions.Center };
        icon.SetDynamicResource(GlyphView.TintProperty, "Accent");
        return icon;
    }

    private static Label Text(string value, int size, bool bold = false) => new()
    {
        Text = value, FontSize = size, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
        VerticalOptions = LayoutOptions.Center
    };

    private static Label Caption(string text)
    {
        var label = Text(text, 14);
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    private static Button Link(string title, string id, Action? clicked = null, bool secondary = false)
    {
        var button = new Button
        {
            AutomationId = id, Text = title, Padding = new Thickness(10, 8), FontSize = secondary ? 14 : 15,
            MinimumHeightRequest = 48, MinimumWidthRequest = 0, LineBreakMode = LineBreakMode.WordWrap
        };
        if (secondary) button.SetDynamicResource(StyleProperty, "SecondaryButton");
        if (clicked != null) button.Clicked += (_, _) => clicked();
        return button;
    }

    // A native button gives the entire card a single accessible action and keyboard focus.
    private static Button Overlay(Grid row, string id, Action? clicked = null)
    {
        foreach (View child in row.Children) AutomationProperties.SetExcludedWithChildren(child, true);
        var button = new Button { AutomationId = id, BackgroundColor = Colors.Transparent, Padding = 0, MinimumHeightRequest = 48 };
        if (clicked != null) button.Clicked += (_, _) => clicked();
        row.Add(button);
        Grid.SetColumnSpan(button, row.ColumnDefinitions.Count);
        return button;
    }

    private static void Highlight(Button button, bool selected)
    {
        button.SetDynamicResource(BackgroundColorProperty, selected ? "CardSurface" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, "Accent");
        SemanticProperties.SetDescription(button, selected ? button.Text + ", selected" : button.Text);
    }
}
