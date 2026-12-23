namespace CalorieContext.Mobile;

internal enum QuickAddAction { Breakfast, Lunch, Dinner, Snacks, Water, Barcode, CheckIn, Biometric, BuildMeal }

internal sealed class QuickAddPage : ContentPage
{
    private readonly TaskCompletionSource<QuickAddAction?> selection = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    internal QuickAddPage(DateOnly day)
    {
        SetDynamicResource(BackgroundColorProperty, "CardSurface");
        var heading = new Label
        {
            Text = "Quick add", FontSize = 24, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center
        };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        var date = new Label { Text = day.ToString("D"), FontSize = 14, Margin = new Thickness(0, 0, 0, 12) };
        date.SetDynamicResource(StyleProperty, "Caption");
        var close = new Button
        {
            Text = "Cancel", AutomationId = "QuickAddCancel", HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center, BackgroundColor = Colors.Transparent, Padding = new Thickness(8, 4)
        };
        close.SetDynamicResource(Button.TextColorProperty, "Accent");
        close.Clicked += async (_, _) => await CloseAsync(null);
        var header = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Padding = new Thickness(16, 8, 8, 0),
            ColumnSpacing = 8
        };
        header.Add(heading);
        header.Add(close, 1);

        var meals = new Grid
        {
            ColumnDefinitions = [new(), new()], RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)],
            ColumnSpacing = 8, RowSpacing = 8, Margin = new Thickness(0, 0, 0, 8)
        };
        meals.Add(Choice(QuickAddAction.Breakfast, "Breakfast", AppGlyph.Breakfast, tile: true), 0, 0);
        meals.Add(Choice(QuickAddAction.Lunch, "Lunch", AppGlyph.Lunch, tile: true), 1, 0);
        meals.Add(Choice(QuickAddAction.Dinner, "Dinner", AppGlyph.Dinner, tile: true), 0, 1);
        meals.Add(Choice(QuickAddAction.Snacks, "Snacks", AppGlyph.Food, tile: true), 1, 1);

        var actions = new VerticalStackLayout { Padding = new Thickness(16, 0, 16, 16), Children = { date, meals } };
        actions.Add(Choice(QuickAddAction.BuildMeal, "Meal Builder", AppGlyph.Recipes));
        void AddRow(QuickAddAction action, string title, AppGlyph icon)
        {
            var line = new BoxView { HeightRequest = 1, InputTransparent = true };
            line.SetDynamicResource(BoxView.ColorProperty, "Divider");
            actions.Add(line);
            actions.Add(Choice(action, title, icon));
        }
        AddRow(QuickAddAction.Water, "Log water", AppGlyph.Water);
        AddRow(QuickAddAction.Barcode, "Scan barcode", AppGlyph.Barcode);
        AddRow(QuickAddAction.CheckIn, "Add check-in", AppGlyph.CheckIn);
        AddRow(QuickAddAction.Biometric, "Log biometric", AppGlyph.Health);
        var layout = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        layout.Add(header);
        layout.Add(new ScrollView { Content = actions }, 0, 1);
        Content = layout;
    }

    internal async Task<QuickAddAction?> ChooseAsync(INavigation navigation)
    {
        await navigation.PushModalAsync(this);
        return await selection.Task;
    }

    private View Choice(QuickAddAction action, string title, AppGlyph symbol, bool tile = false)
    {
        var button = new Button
        {
            AutomationId = $"QuickAdd{action}", MinimumHeightRequest = tile ? 56 : 52, MinimumWidthRequest = 0,
            CornerRadius = 14, Padding = 0
        };
        if (tile) button.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        else button.BackgroundColor = Colors.Transparent;
        SemanticProperties.SetDescription(button, title);
        button.Clicked += async (_, _) => await CloseAsync(action);
        var glyph = new GlyphView { Symbol = symbol, WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
        glyph.SetDynamicResource(GlyphView.TintProperty, "Accent");
        var label = new Label
        {
            Text = title, FontSize = tile ? 15 : 16, FontAttributes = FontAttributes.Bold,
            LineBreakMode = LineBreakMode.WordWrap, VerticalOptions = LayoutOptions.Center
        };
        if (tile) label.SetDynamicResource(Label.TextColorProperty, "Accent");
        // At larger text sizes give each meal name the full tile width.
        var stacked = tile && (Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1) > 1.25;
        var foreground = new Grid
        {
            InputTransparent = true, Padding = new Thickness(10, 9), ColumnSpacing = tile ? 8 : 12,
            VerticalOptions = LayoutOptions.Center
        };
        if (stacked)
        {
            foreground.RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)];
            foreground.RowSpacing = 4;
            glyph.HorizontalOptions = LayoutOptions.Center;
            label.HorizontalTextAlignment = TextAlignment.Center;
        }
        else foreground.ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)];
        foreground.Add(glyph);
        foreground.Add(label, stacked ? 0 : 1, stacked ? 1 : 0);
        AutomationProperties.SetExcludedWithChildren(foreground, true);
        return new Grid { Children = { button, foreground } };
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!closing)
            selection.TrySetResult(null);
    }

    private async Task CloseAsync(QuickAddAction? action)
    {
        if (closing)
            return;
        closing = true;
        try
        {
            await Navigation.PopModalAsync();
            selection.TrySetResult(action);
        }
        finally
        {
            selection.TrySetResult(null);
        }
    }
}
