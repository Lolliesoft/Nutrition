using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed class FoodDetailsDialog : Window
{
    public FoodDetailsDialog(Window owner, Food food, string serving, Nutrients nutrition)
    {
        SetResourceReference(StyleProperty, "AppWindow");
        Owner = owner;
        Title = "Food details";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var layout = new Grid { Margin = new Thickness(16, 14, 16, 14) };
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var close = new Button
        {
            Content = "Close", IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(3, 9, 3, 3)
        };
        close.Click += (_, _) => Close();

        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = food.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        var source = new TextBlock { Text = food.Source, TextWrapping = TextWrapping.Wrap };
        source.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        body.Children.Add(source);
        if (food.Barcode is not null)
            body.Children.Add(new TextBlock { Text = $"GTIN {food.Barcode}", TextWrapping = TextWrapping.Wrap });
        if (food.Published is not null)
            body.Children.Add(new TextBlock { Text = $"Published {food.Published}", TextWrapping = TextWrapping.Wrap });

        var nutritionFacts = new NutritionFactsView { Margin = new Thickness(0, 10, 0, 0) };
        nutritionFacts.SetNutrition(serving, nutrition);
        body.Children.Add(nutritionFacts);

        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetRow(close, 1);
        layout.Children.Add(close);
        Content = layout;
    }
}
