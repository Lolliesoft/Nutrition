using System.Windows;
using System.Windows.Controls;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed class FoodDetailsDialog : Window
{
    public FoodDetailsDialog(Window owner, Food food, string serving, Nutrients nutrition, FoodHealthEvidence? evidence = null,
        RecallService? recalls = null)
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
        if (food.MarketCountry is not null)
            body.Children.Add(new TextBlock { Text = $"Market · {food.MarketCountry}", TextWrapping = TextWrapping.Wrap });
        if (recalls is not null && FoodRecallView.AppliesTo(food))
            body.Children.Add(new FoodRecallView(food, recalls));

        var nutritionFacts = new NutritionFactsView { Margin = new Thickness(0, 10, 0, 0) };
        nutritionFacts.SetNutrition(serving, nutrition);
        body.Children.Add(nutritionFacts);
        if (nutrition.Oxalate is double oxalate)
        {
            body.Children.Add(new TextBlock { Text = $"Estimated oxalate {oxalate:0.##} mg for this serving", Margin = new Thickness(0, 8, 0, 0) });
            if (evidence?.OxalateSource is HealthReference study) body.Children.Add(HealthGuidanceView.ReferenceLink(study));
        }
        if (evidence is { Ingredients: string ingredients, FromCatalogIdentity: false })
        {
            var labelDetails = new StackPanel { Margin = new Thickness(4, 6, 4, 4) };
            labelDetails.Children.Add(new TextBlock { Text = ingredients, TextWrapping = TextWrapping.Wrap });
            if (evidence.LabelSource is HealthReference label) labelDetails.Children.Add(HealthGuidanceView.ReferenceLink(label));
            body.Children.Add(new Expander { Header = "Ingredients", Content = labelDetails, Margin = new Thickness(0, 8, 0, 0) });
        }

        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetRow(close, 1);
        layout.Children.Add(close);
        Content = layout;
    }
}
