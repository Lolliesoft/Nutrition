using System.Reflection;
using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

internal sealed class AboutPage : ContentPage
{
    private bool opening;

    internal AboutPage(Func<Task> replayTour)
    {
        Title = "About";
        var installed = AppInfo.Current;
        var icon = new Image { WidthRequest = 44, HeightRequest = 44, Aspect = Aspect.AspectFit };
        icon.SetDynamicResource(Image.SourceProperty, "ToolbarLogo");
        AutomationProperties.SetIsInAccessibleTree(icon, false);
        var badge = new Border
        {
            Content = icon, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = 7, VerticalOptions = LayoutOptions.Center
        };
        badge.SetDynamicResource(BackgroundColorProperty, "Accent");
        var heading = new Label { Text = installed.Name, FontSize = 23, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        var version = new Label { Text = $"Android · v{installed.VersionString} · Build {installed.BuildString}" };
        version.SetDynamicResource(StyleProperty, "Caption");
        var brand = new Grid { ColumnSpacing = 12, ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        brand.Add(badge);
        brand.Add(new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { heading, version } }, 1);

        var policies = Menu(
            ("Health disclaimer", "AboutDisclaimer", AppGlyph.Health, () => Read(AboutTopic.Disclaimer)),
            ("Privacy policy", "AboutPrivacy", AppGlyph.CheckIn, () => Read(AboutTopic.Privacy)),
            ("Terms of service", "AboutTerms", AppGlyph.Notes, () => Read(AboutTopic.Terms)),
            ("Licenses & food sources", "AboutLicenses", AppGlyph.Recipes, () => Read(AboutTopic.Licenses)));
        var extras = Menu(
            ("Version details", "AboutVersion", AppGlyph.Information, () => Navigation.PushAsync(new VersionPage())),
            ("Replay guided tour", "AboutReplayTour", AppGlyph.Target, replayTour));

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(18, 20, 18, 24), Spacing = 16, MaximumWidthRequest = 580,
                Children = { brand, policies, extras, Studio() }
            }
        };
        Task Read(AboutTopic topic) => Navigation.PushAsync(new AboutPolicyPage(topic));
    }

    private Border Menu(params (string Text, string Id, AppGlyph Symbol, Func<Task> Open)[] items)
    {
        var list = new VerticalStackLayout();
        foreach (var (text, id, symbol, open) in items)
        {
            if (list.Children.Count != 0)
            {
                var rule = new BoxView { HeightRequest = 1 };
                rule.SetDynamicResource(BoxView.ColorProperty, "Divider");
                list.Add(rule);
            }
            var row = new Grid
            {
                ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
                ColumnSpacing = 12, MinimumHeightRequest = 54
            };
            var icon = new GlyphView { Symbol = symbol, WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
            icon.SetDynamicResource(GlyphView.TintProperty, "Accent");
            var label = new Label { Text = text, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 9) };
            var arrow = new Label { Text = "›", FontSize = 25, VerticalOptions = LayoutOptions.Center };
            arrow.SetDynamicResource(Label.TextColorProperty, "Accent");
            AutomationProperties.SetIsInAccessibleTree(label, false);
            AutomationProperties.SetIsInAccessibleTree(arrow, false);
            row.Add(icon);
            row.Add(label, 1);
            row.Add(arrow, 2);
            var button = new Button { AutomationId = id, BackgroundColor = Colors.Transparent, Padding = 0 };
            SemanticProperties.SetDescription(button, text);
            button.Clicked += async (_, _) =>
            {
                if (opening || Navigation.NavigationStack.LastOrDefault() != this) return;
                opening = true;
                try { await open(); }
                finally { opening = false; }
            };
            row.Add(button);
            Grid.SetColumnSpan(button, 3);
            list.Add(row);
        }
        var card = new Border { Content = list, Padding = new Thickness(14, 2) };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        return card;
    }

    private static Border Studio()
    {
        // The notice should still show the release year after New Year's Day.
        var year = typeof(AboutPage).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "BuildYear")?.Value;
        var credit = new Label
        {
            AutomationId = "StudioCopyright", Text = $"© {year} Chunky Corduroy Studios Inc.",
            HorizontalTextAlignment = TextAlignment.Center, TextColor = Colors.White, FontSize = 13
        };
        var logo = new ImageButton
        {
            AutomationId = "StudioLogo", Aspect = Aspect.AspectFit, HeightRequest = 120,
            Padding = 0, BackgroundColor = Colors.Transparent,
            Source = ImageSource.FromStream(_ => FileSystem.Current.OpenAppPackageFileAsync("chunky-corduroy.png"))
        };
        var panel = new VerticalStackLayout { Spacing = 3, Children = { logo, credit } };
        bool large = false;
        void Resize()
        {
            logo.HeightRequest = large ? Math.Max(120, panel.Width * 2 / 3) : 120;
            SemanticProperties.SetDescription(logo, large ? "Shrink Chunky Corduroy Studios logo" : "Enlarge Chunky Corduroy Studios logo");
        }
        Resize();
        panel.SizeChanged += (_, _) => Resize();
        logo.Clicked += (_, _) => { large = !large; Resize(); };
        return new Border
        {
            StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = new Thickness(6, 3, 6, 12),
            BackgroundColor = Color.FromArgb("#020821"), Content = panel
        };
    }
}
