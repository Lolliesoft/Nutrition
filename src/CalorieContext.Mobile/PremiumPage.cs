using System.Globalization;
using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

internal sealed class PremiumPage : ContentPage
{
    private enum Panel { Access, Plans, Checkout, CancelRenewal }

    // Example prices only. This page never opens a store or accepts payment details.
    private const decimal AnnualPrice = 49.99m, MonthlyPrice = 8.99m;
    private static string Money(decimal price) => "$" + price.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Price(PremiumPlan plan) => Money(plan == PremiumPlan.Annual ? AnnualPrice : MonthlyPrice);
    private static string Period(PremiumPlan plan) => plan == PremiumPlan.Annual ? "year" : "month";
    private static string LocalDate(DateTimeOffset? time) => time?.ToLocalTime() is { } local
        ? $"{local:MMM d, yyyy} · {local:t}" : "Unavailable";

    private readonly Label status = new() { AutomationId = "PremiumStatus", FontSize = 14, TextColor = Colors.White };
    private readonly ScrollView scroll = new();
    private readonly VerticalStackLayout body = new() { Spacing = 10 };
    private readonly Button access, plans;
    private PremiumFeature? feature;
    private PremiumPlan cycle = PremiumPlan.Annual;
    private Panel panel;
    private PremiumStatus displayed;

    internal PremiumPage(PremiumFeature? feature = null)
    {
        Title = "Premium";
        this.feature = feature;
        var current = PremiumAccess.Current;
        if (current.IsPaid) cycle = current.Plan;

        var simulator = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new(new GridLength(3, GridUnitType.Star)), new(new GridLength(2, GridUnitType.Star))]
        };
        var warning = Text("Test mode · No payments", 13, true);
        warning.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
        simulator.Add(warning);
        var preview = Link("Preview as  ▾", "PremiumSimulator", secondary: true);
        SemanticProperties.SetDescription(preview, "Choose a test membership or reset test purchases");
        preview.SetDynamicResource(BackgroundColorProperty, "WaterSurface");
        preview.Clicked += async (_, _) => await ChooseScenario(preview);
        simulator.Add(preview, 1);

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
            Spacing = 12, Padding = new Thickness(15, 8, 15, 24), Children = { simulator, strip, body }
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

    private void Show(Panel next, string? message = null)
    {
        var current = PremiumAccess.Current;
        displayed = current;
        if (current.IsPaid) cycle = current.Plan;
        if ((next == Panel.Checkout && current.IsPaid) || (next == Panel.CancelRenewal && current.Mode != PremiumMode.Active))
            next = Panel.Plans;
        panel = next;
        status.Text = current.Mode switch
        {
            PremiumMode.Unlocked => "All features unlocked",
            PremiumMode.Trial => $"Trial · Day {current.TrialDay} of 10",
            PremiumMode.LastDay => "Trial · Last day",
            PremiumMode.Free => "Free · Trial ended",
            PremiumMode.Active => "Premium active",
            PremiumMode.Canceled => "Renewal canceled",
            _ => "Free · Plan ended"
        };
        plans.Text = current.IsPaid ? "Membership" : "Plans";
        Highlight(access, next == Panel.Access);
        Highlight(plans, next != Panel.Access);
        body.Clear();
        if (message != null)
        {
            var notice = Text(message, 14, true);
            notice.AutomationId = "PremiumNotice";
            notice.SetDynamicResource(Label.TextColorProperty, "WaterAccent");
            var box = new Border { Content = notice, StrokeThickness = 0, Padding = 12, StrokeShape = new RoundRectangle { CornerRadius = 12 } };
            box.SetDynamicResource(BackgroundColorProperty, "WaterSurface");
            body.Add(box);
            SemanticScreenReader.Default.Announce(message);
        }
        switch (next)
        {
            case Panel.Access: MyAccess(current); break;
            case Panel.Checkout: Checkout(); break;
            case Panel.CancelRenewal: CancelRenewal(current); break;
            default:
                if (current.IsPaid) Membership(current);
                else Plans(current);
                break;
        }
        if (scroll.Handler != null) _ = scroll.ScrollToAsync(0, 0, false);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) window.Resumed += OnResume;
        OnResume(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= OnResume;
        base.OnDisappearing();
    }

    private void OnResume(object? sender, EventArgs e)
    {
        if (displayed != PremiumAccess.Current || panel == Panel.Checkout) Show(panel);
    }

    protected override bool OnBackButtonPressed()
    {
        if (panel is not (Panel.Checkout or Panel.CancelRenewal)) return base.OnBackButtonPressed();
        Show(Panel.Plans);
        return true;
    }

    private async Task ChooseScenario(Button button)
    {
        (string Title, PremiumMode Mode, PremiumPlan Plan)[] choices =
        [
            ("Unlocked · All features", PremiumMode.Unlocked, cycle),
            ("Start 10-day trial", PremiumMode.Trial, cycle),
            ("Trial · Last day", PremiumMode.LastDay, cycle),
            ("Free · Trial ended", PremiumMode.Free, cycle),
            ("Premium · Annual", PremiumMode.Active, PremiumPlan.Annual),
            ("Premium · Monthly", PremiumMode.Active, PremiumPlan.Monthly),
            ("Renewal canceled", PremiumMode.Canceled, cycle),
            ("Free · Plan expired", PremiumMode.Expired, cycle)
        ];
        const string reset = "Reset test purchases";
        button.IsEnabled = false;
        try
        {
            var picked = await DisplayActionSheetAsync("Test access on this device", "Cancel", null,
                [.. choices.Select(item => item.Title), reset]);
            if (picked == reset)
            {
                if (!await DisplayAlertAsync(reset, "Clear simulated purchases and unlock all features? Your diary stays as it is.", "Reset", "Cancel")) return;
                PremiumAccess.Reset();
                cycle = PremiumPlan.Annual;
            }
            else
            {
                int index = Array.FindIndex(choices, choice => choice.Title == picked);
                if (index < 0) return;
                var choice = choices[index];
                cycle = choice.Plan;
                PremiumAccess.Select(choice.Mode, cycle);
            }
            feature = null;
            Show(PremiumAccess.Current.IsPaid ? Panel.Plans : Panel.Access);
        }
        finally { button.IsEnabled = true; }
    }

    private void MyAccess(PremiumStatus current)
    {
        var (title, detail) = current.Mode switch
        {
            PremiumMode.Unlocked => ("Everything is unlocked", "Tap Preview as to test a trial, free access or a membership on this device."),
            PremiumMode.Active => ("Everything is unlocked", $"Simulated renewal on {LocalDate(current.PaidUntil)} for {Price(current.Plan)}."),
            PremiumMode.Canceled => ("Renewal is off", $"You keep all features until {LocalDate(current.PaidUntil)}."),
            PremiumMode.Trial or PremiumMode.LastDay => ("Your 10-day trial", TrialEnd(current)),
            _ => (current.Mode == PremiumMode.Expired ? "Your plan has ended" : "Your trial has ended",
                "Keep logging food and activities. Your previous entries are still here.")
        };
        Intro(title, detail);
        var list = new VerticalStackLayout();
        Row(Icon(AppGlyph.Diary), "Basic diary & food search");
        Row(Icon(AppGlyph.Steps), "Activity check-ins");
        foreach (var item in Enum.GetValues<PremiumFeature>())
        {
            View icon = item switch
            {
                PremiumFeature.Barcode => Icon(AppGlyph.Barcode),
                PremiumFeature.Health => Icon(AppGlyph.Health),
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
        body.Add(Link(current.IsPaid ? "Manage membership" : "See Premium plans", "PremiumSeePlans", () => Show(Panel.Plans)));

        void Row(View glyph, string text, PremiumFeature? item = null)
        {
            bool locked = item.HasValue && !current.Allows(item.Value);
            string tag = locked ? "Premium" : item.HasValue && current.IsTrial ? "Trial" : "Included";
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

    private static string TrialEnd(PremiumStatus current) =>
        $"Trial ends {LocalDate(current.TrialEnds)}. No automatic charge. Windows restore is included. Importing or exporting Android backups requires Premium.";

    private static string FeatureDescription(PremiumFeature item) => item switch
    {
        PremiumFeature.Barcode => "Look up a product by scanning its package. Searching foods by name stays free.",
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
            string requirement = current.IsTrial ? "Android backup import and export require Premium. Your trial includes Windows restore." : "This feature requires Premium.";
            Intro(item.Name(), $"{requirement} {FeatureDescription(item)}");
        }
        else
        {
            string intro = current.IsTrial ? TrialEnd(current) : current.Mode == PremiumMode.Unlocked
                ? "All features are already unlocked. Preview the example plans below."
                : "Keep using the free diary or unlock all features.";
            Intro("Choose your plan", intro);
        }
        Benefit(AppGlyph.Copy, "Android backups & Windows restore");
        Benefit(AppGlyph.Barcode, "Barcode scanner, health tools & fasting");
        Benefit(AppGlyph.Recipes, "Meal planning, recipes, pantry & shopping");

        var terms = Caption("");
        var annual = PlanOption(PremiumPlan.Annual);
        var monthly = PlanOption(PremiumPlan.Monthly);
        annual.Button.Clicked += (_, _) => SelectPlan(PremiumPlan.Annual);
        monthly.Button.Clicked += (_, _) => SelectPlan(PremiumPlan.Monthly);
        body.Add(annual.Card);
        body.Add(monthly.Card);
        body.Add(terms);
        SelectPlan(cycle);
        body.Add(Link("Preview checkout", "PremiumCheckout", () => Show(Panel.Checkout)));
        string leave = current.IsTrial ? "Keep trying it free" : current.Mode == PremiumMode.Unlocked ? "My access" : "Continue free";
        body.Add(Pair(Link(leave, "PremiumKeepAccess", () => { feature = null; Show(Panel.Access); }, true),
            Link("Restore purchase", "PremiumRestore", Restore, true)));
        body.Add(Caption("Savings compare one annual plan with 12 monthly payments. Restoring checks test purchases on this device only."));

        void SelectPlan(PremiumPlan plan)
        {
            cycle = plan;
            annual.Select(plan == PremiumPlan.Annual);
            monthly.Select(plan == PremiumPlan.Monthly);
            terms.Text = $"Example price · {Price(plan)} per {Period(plan)}. Renewal is automatic until canceled in the simulation. No money will be taken.";
        }
    }

    private void Checkout()
    {
        var now = DateTimeOffset.UtcNow;
        var renewal = cycle == PremiumPlan.Annual ? now.AddYears(1) : now.AddMonths(1);
        Intro("Simulated checkout", "This preview does not contact Google Play. No payment will be taken.");
        body.Add(Details(("CalorieContext Premium", cycle.ToString()), ("Example price", Price(cycle)),
            ("Next renewal", LocalDate(renewal)), ("Then", $"{Price(cycle)} per {Period(cycle)}")));
        body.Add(Caption("Confirm to test Premium access on this device. You can cancel the simulated renewal under Membership."));
        body.Add(Link("Simulate purchase", "PremiumConfirm", () =>
        {
            PremiumAccess.Purchase(cycle);
            string message = feature.HasValue ? $"You unlocked {feature.Value.Name()}. Go back to try it." : "Test purchase complete. No payment was taken.";
            feature = null;
            Show(Panel.Plans, message);
        }));
        body.Add(Link("Return to plans", "PremiumReturn", () => Show(Panel.Plans), true));
    }

    private void Membership(PremiumStatus current)
    {
        bool canceled = current.Mode == PremiumMode.Canceled;
        Intro(canceled ? "Renewal is off" : "You have Premium", canceled
            ? "You keep every feature until the end of this test period."
            : "All features are available, including backups and restores.");
        body.Add(Details(("Plan", current.Plan.ToString()), ("Example price", $"{Price(current.Plan)} / {Period(current.Plan)}"),
            (canceled ? "Access ends" : "Next renewal", LocalDate(current.PaidUntil)), ("Automatic renewal", canceled ? "Off" : "On")));
        if (canceled)
            body.Add(Link("Preview after expiry", "PremiumExpire", () =>
            {
                PremiumAccess.Select(PremiumMode.Expired, cycle);
                Show(Panel.Access);
            }));
        else body.Add(Link("Manage renewal", "PremiumManage", () => Show(Panel.CancelRenewal)));
        body.Add(Link("View my access", "PremiumViewAccess", () => Show(Panel.Access), true));
    }

    private void CancelRenewal(PremiumStatus current)
    {
        Intro("Cancel renewal?", "This only changes your test membership. No Google Play subscription is affected.");
        body.Add(Details(("Plan", current.Plan.ToString()), ("Access through", LocalDate(current.PaidUntil))));
        body.Add(Caption("You keep all Premium features until this period ends. Your existing entries stay saved."));
        body.Add(Link("Simulate canceling renewal", "PremiumCancelRenewal", () =>
        {
            PremiumAccess.Cancel();
            Show(Panel.Plans, "Simulated renewal canceled.");
        }));
        body.Add(Link("Keep membership", "PremiumKeepRenewal", () => Show(Panel.Plans), true));
    }

    private void Restore()
    {
        bool restored = PremiumAccess.Restore();
        if (restored) feature = null;
        Show(Panel.Plans, restored ? "Test purchase restored on this device." : "No active test purchase found on this device.");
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

    private static (Border Card, Button Button, Action<bool> Select) PlanOption(PremiumPlan plan)
    {
        bool annual = plan == PremiumPlan.Annual;
        string rate = $"{Price(plan)} / {Period(plan)}";
        string saving = $"Save {Math.Round((1 - AnnualPrice / (12 * MonthlyPrice)) * 100)}%";
        string description = annual ? $"About {Money(AnnualPrice / 12)} per month" : "Billed every month";
        var row = new Grid { ColumnSpacing = 10, ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        var dot = new BoxView { WidthRequest = 10, HeightRequest = 10, CornerRadius = 5 };
        dot.SetDynamicResource(BoxView.ColorProperty, "Accent");
        var radio = new Border
        {
            WidthRequest = 20, HeightRequest = 20, StrokeThickness = 2, Padding = 5,
            StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = dot, VerticalOptions = LayoutOptions.Center
        };
        row.Add(radio);
        var amount = Text(rate, 16, true);
        amount.HorizontalTextAlignment = TextAlignment.End;
        var lines = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(0, 11) };
        lines.Add(Pair(Text(plan.ToString(), 16, true), amount));
        var notes = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 5 };
        notes.Add(Caption(description));
        if (annual)
        {
            var offer = Text(saving, 12, true);
            offer.SetDynamicResource(Label.TextColorProperty, "MealProteinText");
            var tag = new Border { Content = offer, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 7 },
                Padding = new Thickness(6, 3), VerticalOptions = LayoutOptions.Center };
            tag.SetDynamicResource(BackgroundColorProperty, "WaterSurface");
            notes.Add(tag, 1);
        }
        lines.Add(notes);
        row.Add(lines, 1);
        var button = Overlay(row, $"Premium{plan}");
        var card = Card(row);
        return (card, button, selected =>
        {
            dot.IsVisible = selected;
            radio.SetDynamicResource(Border.StrokeProperty, selected ? "AccentStroke" : "CardStroke");
            card.SetDynamicResource(Border.StrokeProperty, selected ? "AccentStroke" : "CardStroke");
            card.StrokeThickness = selected ? 2 : 1;
            card.SetDynamicResource(BackgroundColorProperty, selected ? "AccentSurface" : "CardSurface");
            SemanticProperties.SetDescription(button, $"{plan}, {rate}. {description}. " + (annual ? $"{saving}. " : "") +
                (selected ? "Selected." : "Select this plan."));
        });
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
