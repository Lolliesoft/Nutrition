using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed class FoodDetailsDialog : Window
{
    public FoodDetailsDialog(Window owner, Food food, string serving, IEnumerable<(string Label, string Value)> nutrients)
    {
        SetResourceReference(StyleProperty, "AppWindow");
        Owner = owner;
        Title = "Food details";
        Width = 430;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var layout = new DockPanel { Margin = new Thickness(18) };
        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        layout.Children.Add(close);

        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = food.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        var source = new TextBlock { Text = food.Source, TextWrapping = TextWrapping.Wrap };
        source.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        body.Children.Add(source);
        if (food.Barcode is not null)
            body.Children.Add(new TextBlock { Text = $"GTIN {food.Barcode}" });
        if (food.Published is not null)
            body.Children.Add(new TextBlock { Text = $"Published {food.Published}" });

        body.Children.Add(new TextBlock
        {
            Text = $"Nutrition per serving ({serving})", FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 5)
        });
        foreach (var (label, value) in nutrients)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var amount = new TextBlock { Text = value, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(amount, Dock.Right);
            row.Children.Add(amount);
            row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(row);
        }

        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = layout;
    }
}
