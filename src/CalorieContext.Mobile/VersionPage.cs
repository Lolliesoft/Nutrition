namespace CalorieContext.Mobile;

internal sealed class VersionPage : ContentPage
{
    internal VersionPage()
    {
        Title = "Version";
        var installed = AppInfo.Current;
        var logo = new Image { WidthRequest = 66, HeightRequest = 66, Aspect = Aspect.AspectFit };
        logo.SetDynamicResource(Image.SourceProperty, "ToolbarLogo");
        var brand = new Border { Padding = 14, StrokeThickness = 0, Content = logo,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 24 },
            HorizontalOptions = LayoutOptions.Center };
        brand.SetDynamicResource(BackgroundColorProperty, "Accent");
        var fields = new VerticalStackLayout { Spacing = 16 };
        Add("Version", installed.VersionString);
        Add("Build", installed.BuildString);
        Add("Platform", "Android");
        var card = new Border { Content = fields };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        var copy = new Button { Text = "Copy version details", AutomationId = "CopyVersion" };
        copy.SetDynamicResource(StyleProperty, "SecondaryButton");
        var status = new Label { HorizontalTextAlignment = TextAlignment.Center };
        copy.Clicked += async (_, _) =>
        {
            try
            {
                await Clipboard.Default.SetTextAsync($"CalorieContext Android v{installed.VersionString} (build {installed.BuildString})");
                status.Text = "Version details copied";
            }
            catch (Exception ex) when (ex is InvalidOperationException or Java.Lang.RuntimeException)
            {
                status.Text = "Clipboard unavailable";
            }
        };
        Content = new ScrollView { Content = new VerticalStackLayout
        {
            Padding = new Thickness(20, 36), Spacing = 18,
            Children = { brand, new Label { Text = "CalorieContext", FontSize = 26, FontAttributes = FontAttributes.Bold,
                HorizontalTextAlignment = TextAlignment.Center }, card, copy, status }
        }};
        void Add(string name, string value)
        {
            var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
            row.Add(new Label { Text = name });
            row.Add(new Label { Text = value, AutomationId = "Installed" + name, FontAttributes = FontAttributes.Bold }, 1);
            fields.Add(row);
        }
    }
}
