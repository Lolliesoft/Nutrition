using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed class FoodRecallView : Border
{
    private static readonly MarketChoice[] MarketChoices =
    [
        new("Compare Canada and the U.S.", null),
        new("Canada", RecallMarket.Canada),
        new("United States", RecallMarket.UnitedStates)
    ];

    private readonly RecallService service;
    private readonly TextBox barcode;
    private readonly ComboBox market;
    private readonly TextBox lot;
    private readonly TextBlock summary = Text("");
    private readonly TextBlock coverage = Text("", muted: true);
    private readonly StackPanel results = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly Expander expander;
    private readonly Button refresh;
    private bool refreshing;

    internal static bool AppliesTo(Food food) => food.Kind == "Branded";

    internal FoodRecallView(Food food, RecallService service)
    {
        this.service = service;
        SetResourceReference(StyleProperty, "Panel");
        Margin = new Thickness(0, 8, 0, 3);
        Padding = new Thickness(11, 7, 11, 5);

        var title = Text("Recall check", emphasis: true);
        title.FontSize = 15;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        var header = new StackPanel();
        header.Children.Add(title);
        header.Children.Add(summary);

        var body = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        barcode = new TextBox { Text = food.Barcode ?? "", MaxLength = 35 };
        AddField(body, "Package barcode (UPC or GTIN)", barcode);

        market = new ComboBox { ItemsSource = MarketChoices, DisplayMemberPath = nameof(MarketChoice.Label), SelectedIndex = 0 };
        AddField(body, "Market where purchased", market);
        if (!string.IsNullOrWhiteSpace(food.MarketCountry))
            body.Children.Add(Text($"Catalog market · {food.MarketCountry}", muted: true));

        lot = new TextBox { MaxLength = 64 };
        AddField(body, "Package lot number (optional)", lot);

        refresh = new Button
        {
            Content = "Refresh notices", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 3),
            ToolTip = "Downloads public notices from CFIA and FDA. Package details stay on this device."
        };
        body.Children.Add(refresh);
        body.Children.Add(coverage);
        body.Children.Add(results);
        body.Children.Add(Text("This checks recent notices with barcodes. Check the agencies’ listings for additional recalls.", muted: true));
        body.Children.Add(HealthGuidanceView.ReferenceLink(RecallSource.Canada.Listing));
        body.Children.Add(HealthGuidanceView.ReferenceLink(RecallSource.UnitedStates.Listing));
        body.Children.Add(HealthGuidanceView.ReferenceLink(new HealthReference("U.S. USDA recalls and public health alerts",
            "https://www.fsis.usda.gov/recalls")));

        expander = new Expander { Header = header, Content = body, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(expander, "Recall check");
        Child = expander;

        barcode.TextChanged += (_, _) => Render();
        market.SelectionChanged += (_, _) => Render();
        lot.TextChanged += (_, _) => Render();
        barcode.PreviewKeyDown += KeepEnterInRecallCheck;
        lot.PreviewKeyDown += KeepEnterInRecallCheck;
        expander.Expanded += (_, _) => Render();
        expander.Collapsed += (_, _) => Render();
        refresh.Click += async (_, _) =>
        {
            refreshing = true;
            refresh.IsEnabled = false;
            Render();
            try { await service.RefreshAsync(); }
            finally
            {
                refreshing = false;
                refresh.IsEnabled = true;
                Render();
            }
        };
        Render();
    }

    private void Render()
    {
        var selectedMarket = (market.SelectedItem as MarketChoice)?.Market;
        var feeds = service.FeedsFor(selectedMarket).ToArray();
        var matches = service.Find(barcode.Text, selectedMarket, lot.Text);
        var now = service.Now;
        coverage.Text = refreshing ? "Downloading recent public notices…" : string.Join("\n", feeds.Select(feed => Coverage(feed, now)));
        string message;
        string tone = "MutedText";
        if (matches.FirstOrDefault() is RecallMatch first)
        {
            message = MatchLabel(first);
            tone = first.ExactLot ? "DangerText" : "WarningText";
            if (matches.Count > 1) message += $" · +{matches.Count - 1} more";
        }
        else if (ProductIdentity.Gtin(barcode.Text) is null)
            message = "Enter the barcode printed on the package.";
        else if (refreshing)
            message = "Checking recent notices…";
        else if (feeds.All(feed => feed.Snapshot is null))
            message = "Refresh to check recent notices.";
        else if (feeds.Any(feed => !feed.IsFresh(now) || feed.Snapshot is { UnavailablePages: > 0 }))
            message = "No barcode match in the available notices. Coverage is limited.";
        else
            message = "No barcode match in the downloaded notices.";
        summary.Text = message;
        summary.SetResourceReference(TextBlock.ForegroundProperty, tone);
        summary.FontWeight = matches.Count > 0 ? FontWeights.SemiBold : FontWeights.Normal;
        summary.Visibility = expander.IsExpanded && matches.Count > 0 ? Visibility.Collapsed : Visibility.Visible;

        results.Children.Clear();
        foreach (var match in matches)
        {
            var heading = Text(MatchLabel(match), emphasis: true);
            heading.SetResourceReference(TextBlock.ForegroundProperty, match.ExactLot ? "DangerText" : "WarningText");
            results.Children.Add(heading);
            string date = match.Notice.Item.Published is DateOnly published ? $" · {published:MMM d, yyyy}" : "";
            results.Children.Add(Text($"{match.Source.Name}{date} · {match.Notice.Item.Title}", emphasis: true));
            if (match.Package.Product.Length > 0) results.Children.Add(Text(match.Package.Product));
            if (match.Package.Details.Length > 0) results.Children.Add(Text(match.Package.Details));
            if (match.Notice.Distribution.Length > 0) results.Children.Add(Text($"Distribution · {match.Notice.Distribution}"));
            if (match.Source.NoticeUri(match.Notice.Item.Url) is Uri uri)
                results.Children.Add(HealthGuidanceView.ReferenceLink(new($"Open {match.Source.Name} notice", uri.AbsoluteUri)));
        }

        if (matches.Count > 0)
            results.Children.Add(Text("Compare the size, printed dates, and where it was sold with the official notice. Follow the agency’s instructions if your package matches.", muted: true));
    }

    private static string Coverage(RecallFeedState feed, DateTimeOffset now)
    {
        if (feed.Snapshot is not RecallSnapshot snapshot)
            return feed.RefreshFailed ? $"{feed.Source.Name} · Feed unavailable" : $"{feed.Source.Name} · Ready to download";

        int checkedNotices = snapshot.Notices.Count(notice => notice.Current);
        int barcodes = snapshot.Notices.Count(notice => notice.Current && notice.Packages.Length > 0);
        string summary = $"{feed.Source.Name} · {barcodes} of {checkedNotices} checked notices had barcodes · {snapshot.CheckedAt.ToLocalTime():MMM d, h:mm tt}";
        if (feed.RefreshFailed) summary += " · Refresh failed";
        else if (!feed.IsFresh(now)) summary += " · Refresh for newer notices";
        if (snapshot.UnavailablePages > 0) summary += $" · {snapshot.UnavailablePages} unavailable";
        if (feed.CacheWriteFailed) summary += " · Offline save failed";
        return summary;
    }

    private static string MatchLabel(RecallMatch match)
    {
        if (!match.Package.ProductListed) return "Barcode mentioned · Read official notice";
        if (match.ExactLot) return "Barcode and lot match";
        if (!match.Fresh) return "Saved barcode match · Refresh notices";
        return "Barcode match · Check package lot number";
    }

    private static void AddField(Panel container, string label, Control control)
    {
        var caption = Text(label);
        caption.Margin = new Thickness(0, 4, 0, 0);
        container.Children.Add(caption);
        AutomationProperties.SetLabeledBy(control, caption);
        container.Children.Add(control);
    }

    private static void KeepEnterInRecallCheck(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter) args.Handled = true;
    }

    private static TextBlock Text(string message, bool emphasis = false, bool muted = false)
    {
        var block = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        if (emphasis) block.FontWeight = FontWeights.SemiBold;
        if (muted) block.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        return block;
    }

    private sealed record MarketChoice(string Label, RecallMarket? Market);
}
