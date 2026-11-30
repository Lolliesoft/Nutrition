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
    readonly TextBlock preview, error, advice;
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
        var body=new StackPanel{Margin=new Thickness(18)};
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
                var item = new ComboBoxItem { Content = option == DiaryMeals.LegacySnacks ? "Snacks (no time)" : option, Tag = option };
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
        preview=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3,12,3,4)};body.Children.Add(preview);
        advice=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12};
        if(healthProfile.Enabled){var details=new Expander{Header="Health guidance — review before adding",IsExpanded=true,Margin=new Thickness(0,5,0,5),Content=new ScrollViewer{Content=advice,MaxHeight=200,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};body.Children.Add(details);}
        error=new TextBlock{TextWrapping=TextWrapping.Wrap};
        error.SetResourceReference(TextBlock.ForegroundProperty,"DangerText");
        body.Children.Add(error);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
        buttons.Children.Add(new Button{Content="Cancel",IsCancel=true});
        add=new Button{Content=$"Add to {meal}",IsDefault=true};add.SetResourceReference(StyleProperty,"Primary");buttons.Children.Add(add);body.Children.Add(buttons);
        if (mealPicker != null)
            mealPicker.SelectionChanged += (_, _) =>
            {
                if (mealPicker.SelectedItem is not ComboBoxItem { Tag: string value }) return;
                SelectedMeal = value;
                add.Content = $"Add to {value}";
            };
        MaxHeight=SystemParameters.WorkArea.Height;Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        serving.SelectionChanged+=(_,_)=>UpdatePreview();quantity.TextChanged+=(_,_)=>UpdatePreview();
        add.Click+=(_,_)=>{if(UpdatePreview())DialogResult=true;};
        Loaded+=(_,_)=>{quantity.Focus();quantity.SelectAll();};UpdatePreview();
    }
    static string F(double? n)=>n?.ToString("0.##",CultureInfo.CurrentCulture)??"—";
    bool UpdatePreview()
    {
        bool valid=double.TryParse(quantity.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var q)&&double.IsFinite(q)&&q>0;
        if(!valid||serving.SelectedItem is not Serving s||!double.IsFinite(q*s.Amount/food.Reference)||food.Reference<=0)
        {error.Text="Choose a serving and enter a positive quantity.";preview.Text="";advice.Text="";add.IsEnabled=false;return false;}
        var n=food.Nutrition.Scale(q*s.Amount/food.Reference);
        if(n.Values().Any(v=>v.HasValue&&!double.IsFinite(v.Value)))
        {error.Text="Quantity is too large.";preview.Text="";advice.Text="";add.IsEnabled=false;return false;}
        SelectedServing=s;Quantity=q;error.Text="";add.IsEnabled=true;
        preview.Text=$"{F(n.Calories)} Calories  •  Protein {F(n.Protein)} g  •  Carbs {F(n.Carbs)} g\nFat {F(n.Fat)} g  •  Fiber {F(n.Fiber)} g  •  Sodium {F(n.Sodium)} mg";
        if(healthProfile.Enabled)advice.Text=HealthAdvisor.Format(HealthAdvisor.Evaluate(healthProfile,HealthIntegration.Convert(n),foodName:food.Name))+"\n\n"+HealthAdvisor.Disclaimer;
        return true;
    }
}
