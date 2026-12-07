using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

internal sealed class ThemesPage : ContentPage
{
    private readonly App app;
    private readonly BrandPalette initialPalette;
    private readonly List<(BrandPalette Palette, Button Button, Border Border)> tiles = [];

    internal ThemesPage(App app)
    {
        this.app = app;
        initialPalette = app.Palette;
        Title = "Themes";
        var caption = new Label
        {
            Text = "Choose a colour for the app, its splash screen, and its Android icon.",
            Style = (Style)app.Resources["Caption"]
        };
        var grid = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)],
            ColumnSpacing = 10,
            RowSpacing = 10
        };

        for (int index = 0; index < BrandPalette.All.Count; index++)
        {
            if (index % 2 == 0)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var palette = BrandPalette.All[index];
            var button = new Button
            {
                AutomationId = $"Theme_{palette.Key}",
                Style = (Style)app.Resources["SecondaryButton"],
                ImageSource = ImageSource.FromFile(palette.Logo),
                ContentLayout = new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Top, 7),
                FontSize = 14,
                MinimumHeightRequest = 94,
                Padding = new Thickness(4, 9),
                CommandParameter = palette
            };
            button.Clicked += SelectTheme;
            var border = new Border
            {
                Content = button,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
                StrokeThickness = 1
            };
            tiles.Add((palette, button, border));
            grid.Add(border, index % 2, index / 2);
        }

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(18, 14, 18, 20),
                Spacing = 12,
                Children = { caption, grid }
            }
        };
        UpdateSelection();
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (args.DestinationPage is DiaryPage && app.Palette != initialPalette && Platform.CurrentActivity is MainActivity activity)
            Dispatcher.Dispatch(activity.RefreshRecentTask);
    }

    private async void SelectTheme(object? sender, EventArgs args)
    {
        if (sender is not Button { CommandParameter: BrandPalette palette } || palette == app.Palette)
            return;

        try
        {
            app.SelectPalette(palette);
            UpdateSelection();
        }
        catch (Exception error) when (error is Java.Lang.IllegalArgumentException or Java.Lang.SecurityException
            or InvalidOperationException)
        {
            await DisplayAlertAsync("Theme unavailable", "Android could not change the app icon. Try again.", "OK");
        }
    }

    private void UpdateSelection()
    {
        foreach (var (palette, button, border) in tiles)
        {
            bool selected = palette == app.Palette;
            button.Text = selected ? $"✓ {palette.Name}" : palette.Name;
            SemanticProperties.SetDescription(button, selected ? $"{palette.Name}, selected" : palette.Name);
            border.SetDynamicResource(Border.StrokeProperty, selected ? "AccentStroke" : "CardStroke");
            button.SetDynamicResource(Button.BackgroundColorProperty, selected ? "AccentSurface" : "CardSurface");
        }
    }
}
