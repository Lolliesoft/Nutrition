using CalorieSoft.Core;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
namespace NutritionDiary.Wpf;

public sealed class FoodDropDialog : Window
{
    readonly Food food;
    readonly ComboBox serving;
    readonly TextBox quantity;
    readonly NutritionFactsView nutritionFacts;
    readonly TextBlock error, advice;
    readonly HealthProfile healthProfile;
    readonly Button add;
    public string SelectedMeal { get; private set; }
    public Serving SelectedServing { get; private set; }
    public double Quantity { get; private set; }

    public FoodDropDialog(Window owner, Food food, string meal, List<Serving> options, Serving? initialServing,
        double initialQuantity, HealthProfile? profile = null, IReadOnlyList<string>? mealOptions = null)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        this.food=food;healthProfile=profile??new();
        SelectedMeal = meal;
        SelectedServing=initialServing is not null&&options.Contains(initialServing)?initialServing:options[0];
        Quantity=initialQuantity;
        Owner=owner;Title=$"Add food to {meal}";Width=480;SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        var body = new StackPanel();
        var mealLabel=new TextBlock{Text=mealOptions == null ? meal : "Meal",FontSize=13};
        mealLabel.SetResourceReference(TextBlock.ForegroundProperty,"InfoText");
        body.Children.Add(mealLabel);
        ComboBox? mealPicker = null;
        if (mealOptions != null)
        {
            mealPicker = new ComboBox();
            System.Windows.Automation.AutomationProperties.SetName(mealPicker, "Meal");
            foreach (string option in mealOptions)
            {
                var item = new ComboBoxItem { Content = DiaryMeals.DisplayName(option), Tag = option };
                mealPicker.Items.Add(item);
                if (option == meal) mealPicker.SelectedItem = item;
            }
        }
        if (mealPicker != null) body.Children.Add(mealPicker);
        body.Children.Add(new TextBlock{Text=food.Name,FontSize=18,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,14)});
        body.Children.Add(new TextBlock{Text="Serving size"});
        serving=new ComboBox{ItemsSource=options,DisplayMemberPath="Label",SelectedItem=SelectedServing};body.Children.Add(serving);
        body.Children.Add(new TextBlock{Text="Quantity",Margin=new Thickness(0,8,0,0)});
        quantity=new TextBox{Text=Quantity.ToString("R",CultureInfo.CurrentCulture)};body.Children.Add(quantity);
        advice=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12};
        if(healthProfile.Enabled){var details=new Expander{Header="Health guidance — review before adding",IsExpanded=true,Margin=new Thickness(0,5,0,5),Content=new ScrollViewer{Content=advice,MaxHeight=200,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};body.Children.Add(details);}
        nutritionFacts = new NutritionFactsView { Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(nutritionFacts);

        var layout = new Grid { Margin = new Thickness(18, 14, 18, 14) };
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var footer = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        error=new TextBlock{TextWrapping=TextWrapping.Wrap};
        error.SetResourceReference(TextBlock.ForegroundProperty,"DangerText");
        footer.Children.Add(error);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(new Button{Content="Cancel",IsCancel=true});
        add=new Button{Content=$"Add to {meal}",IsDefault=true};add.SetResourceReference(StyleProperty,"Primary");buttons.Children.Add(add);
        footer.Children.Add(buttons);
        Grid.SetRow(footer, 1);
        layout.Children.Add(footer);
        if (mealPicker != null)
            mealPicker.SelectionChanged += (_, _) =>
            {
                if (mealPicker.SelectedItem is not ComboBoxItem { Tag: string value }) return;
                SelectedMeal = value;
                add.Content = $"Add to {value}";
            };
        MaxHeight = SystemParameters.WorkArea.Height;
        Content = layout;
        serving.SelectionChanged+=(_,_)=>UpdatePreview();quantity.TextChanged+=(_,_)=>UpdatePreview();
        add.Click+=(_,_)=>{if(UpdatePreview())DialogResult=true;};
        Loaded+=(_,_)=>{quantity.Focus();quantity.SelectAll();};UpdatePreview();
    }
    bool UpdatePreview()
    {
        var selected = serving.SelectedItem as Serving;
        if (!double.TryParse(quantity.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var count) ||
            !double.IsFinite(count) || count <= 0 || selected is null ||
            food.Reference <= 0 || !double.IsFinite(count * selected.Amount / food.Reference))
            return Invalid("Choose a serving and enter a positive quantity.");

        var nutrition = food.Nutrition.Scale(count * selected.Amount / food.Reference);
        if (nutrition.Values().Any(value => value.HasValue && !double.IsFinite(value.Value)))
            return Invalid("Quantity is too large.");

        SelectedServing = selected;
        Quantity = count;
        error.Visibility = Visibility.Collapsed;
        add.IsEnabled = true;
        nutritionFacts.SetNutrition(selected.Label, nutrition, count);
        if (healthProfile.Enabled)
            advice.Text = HealthAdvisor.Format(HealthAdvisor.Evaluate(healthProfile, HealthIntegration.Convert(nutrition), foodName: food.Name))
                + "\n\n" + HealthAdvisor.Disclaimer;
        return true;

        bool Invalid(string message)
        {
            error.Text = message;
            error.Visibility = Visibility.Visible;
            nutritionFacts.SetNutrition(selected?.Label, null, quantity: null);
            advice.Text = "";
            add.IsEnabled = false;
            return false;
        }
    }
}
