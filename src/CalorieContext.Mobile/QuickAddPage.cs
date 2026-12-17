namespace CalorieContext.Mobile;

internal enum QuickAddAction { Breakfast, Lunch, Dinner, Snacks, Water, Barcode, CheckIn, Biometric, BuildMeal }

internal sealed class QuickAddPage : ContentPage
{
    private readonly TaskCompletionSource<QuickAddAction?> selection = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    internal QuickAddPage(DateOnly day)
    {
        SetDynamicResource(BackgroundColorProperty, "CardSurface");
        var heading = new Label { Text = "Quick add", FontSize = 25, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        var date = new Label { Text = day.ToString("D"), FontSize = 14 };
        date.SetDynamicResource(StyleProperty, "Caption");
        var close = new Button
        {
            Text = "Cancel", AutomationId = "QuickAddCancel", HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start, BackgroundColor = Colors.Transparent
        };
        close.SetDynamicResource(Button.TextColorProperty, "Accent");
        close.Clicked += async (_, _) => await CloseAsync(null);
        var header = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Padding = new Thickness(18, 12, 12, 10),
            ColumnSpacing = 8
        };
        header.Add(new VerticalStackLayout { Spacing = 3, Children = { heading, date } }, 0);
        header.Add(close, 1);

        var actions = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(18, 4, 18, 16) };
        actions.Add(Row(QuickAddAction.Breakfast, "Breakfast", AppGlyph.Breakfast));
        actions.Add(Row(QuickAddAction.Lunch, "Lunch", AppGlyph.Lunch));
        actions.Add(Row(QuickAddAction.Dinner, "Dinner", AppGlyph.Dinner));
        actions.Add(Row(QuickAddAction.Snacks, "Snacks", AppGlyph.Food));
        actions.Add(Row(QuickAddAction.BuildMeal, "Meal Builder", AppGlyph.Recipes));
        actions.Add(Row(QuickAddAction.Water, "Log water", AppGlyph.Water));
        actions.Add(Row(QuickAddAction.Barcode, "Scan barcode", AppGlyph.Barcode));
        actions.Add(Row(QuickAddAction.CheckIn, "Add check-in", AppGlyph.CheckIn));
        actions.Add(Row(QuickAddAction.Biometric, "Log biometric", AppGlyph.Health));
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

    private View Row(QuickAddAction action, string title, AppGlyph symbol)
    {
        var button = new Button
        {
            AutomationId = $"QuickAdd{action}", MinimumHeightRequest = 51, CornerRadius = 12
        };
        button.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        SemanticProperties.SetDescription(button, title);
        button.Clicked += async (_, _) => await CloseAsync(action);
        var glyph = new GlyphView { Symbol = symbol, WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
        glyph.SetDynamicResource(GlyphView.TintProperty, "Accent");
        var label = new Label { Text = title, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        label.SetDynamicResource(Label.TextColorProperty, "Accent");
        var foreground = new HorizontalStackLayout
        {
            Spacing = 14, Padding = new Thickness(14, 8), InputTransparent = true, Children = { glyph, label }
        };
        AutomationProperties.SetIsInAccessibleTree(foreground, false);
        AutomationProperties.SetIsInAccessibleTree(label, false);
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
