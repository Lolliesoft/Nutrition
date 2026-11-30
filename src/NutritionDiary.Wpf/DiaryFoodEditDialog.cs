using CalorieSoft.Core;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace NutritionDiary.Wpf;

public sealed class DiaryFoodEditDialog : Window
{
    readonly DiaryServingEdit plan;
    readonly ComboBox serving,meal;
    readonly TextBox quantity;
    readonly TextBlock calories,error,advice;
    readonly TextBlock[] values;
    readonly Button apply;
    readonly HealthProfile profile;
    public Serving SelectedServing {get;private set;}
    public double Quantity {get;private set;}
    public string Meal {get;private set;}
    static readonly string[] Names=["Calories","Carbohydrates","Fat","Protein","Fiber","Saturated fat","Cholesterol","Sodium","Sugar","Calcium"];
    static readonly string[] Units=[""," g"," g"," g"," g"," g"," mg"," mg"," g"," mg"];
    static string F(double? value)=>value?.ToString("0.##",CultureInfo.CurrentCulture)??"—";
    public DiaryFoodEditDialog(Window owner,DiaryServingEdit plan,IEnumerable<string> meals,HealthProfile profile)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        this.plan=plan;this.profile=profile;
        var row=plan.Original;SelectedServing=plan.Initial;Quantity=row.Quantity;Meal=row.Meal;
        Owner=owner;Title="CalorieSoft — Edit food entry";Width=520;SizeToContent=SizeToContent.Height;
        MaxHeight=SystemParameters.WorkArea.Height;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        var body=new StackPanel{Margin=new Thickness(18)};
        body.Children.Add(new TextBlock{Text=row.Name,FontSize=18,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)});
        body.Children.Add(new TextBlock{Text="Meal"});meal=new ComboBox{ItemsSource=meals.Append(row.Meal).Distinct().ToArray(),SelectedItem=row.Meal};body.Children.Add(meal);
        body.Children.Add(new TextBlock{Text="Serving size",Margin=new Thickness(0,8,0,0)});
        serving=new ComboBox{ItemsSource=plan.Options,DisplayMemberPath="Label",SelectedItem=plan.Initial,IsEnabled=plan.Options.Count>1};body.Children.Add(serving);
        body.Children.Add(new TextBlock{Text="Quantity (e.g. 0.5 for half a serving)",Margin=new Thickness(0,8,0,0)});
        quantity=new TextBox{Text=row.Quantity.ToString("G",CultureInfo.CurrentCulture)};body.Children.Add(quantity);
        if(!plan.Verified)
        {
            var warning=new TextBlock{Text="Original serving retained. The exact catalog serving and nutrient values could not be verified; you can still change quantity using the saved nutrition.",TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(3,4,3,4)};
            warning.SetResourceReference(TextBlock.ForegroundProperty,"WarningText");
            body.Children.Add(warning);
        }
        var panel=new StackPanel{Margin=new Thickness(10)};
        calories=new TextBlock{FontSize=23,FontWeight=FontWeights.Bold,TextWrapping=TextWrapping.Wrap};panel.Children.Add(calories);
        var previous=new TextBlock{Text=$"Previously logged: {F(row.Calories)} Calories",Margin=new Thickness(0,0,0,8)};
        previous.SetResourceReference(TextBlock.ForegroundProperty,"MutedText");
        panel.Children.Add(previous);
        var grid=new UniformGrid{Columns=2};values=new TextBlock[10];
        for(int i=0;i<Names.Length;i++){
            var cell=new StackPanel{Margin=new Thickness(0,3,8,3)};
            var name=new TextBlock{Text=Names[i],FontSize=11};
            name.SetResourceReference(TextBlock.ForegroundProperty,"MutedText");
            cell.Children.Add(name);
            values[i]=new TextBlock{FontWeight=FontWeights.SemiBold};cell.Children.Add(values[i]);
            if(i!=0)grid.Children.Add(cell);
        }
        panel.Children.Add(grid);
        var note=new TextBlock{Text="— = unknown, not zero",FontSize=11};
        note.SetResourceReference(TextBlock.ForegroundProperty,"MutedText");
        panel.Children.Add(note);
        var card=new Border{CornerRadius=new CornerRadius(5),Margin=new Thickness(0,10,0,4),Child=panel};
        card.SetResourceReference(Border.BackgroundProperty,"DetailBackground");
        body.Children.Add(card);
        advice=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12};
        if(profile.Enabled)body.Children.Add(new Expander{Header="Health guidance — updated portion",Margin=new Thickness(0,5,0,5),Content=new ScrollViewer{Content=advice,MaxHeight=160,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        error=new TextBlock{TextWrapping=TextWrapping.Wrap};
        error.SetResourceReference(TextBlock.ForegroundProperty,"DangerText");
        body.Children.Add(error);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        apply=new Button{Content="Apply",IsDefault=true,MinWidth=90};apply.SetResourceReference(StyleProperty,"Primary");buttons.Children.Add(apply);buttons.Children.Add(new Button{Content="Cancel",IsCancel=true,MinWidth=90});body.Children.Add(buttons);
        Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        serving.SelectionChanged+=(_,_)=>Preview();meal.SelectionChanged+=(_,_)=>Preview();quantity.TextChanged+=(_,_)=>Preview();
        apply.Click+=(_,_)=>{if(Preview())DialogResult=true;};Loaded+=(_,_)=>{quantity.Focus();quantity.SelectAll();};Preview();
    }
    bool Preview()
    {
        try{
            if(serving.SelectedItem is not Serving s||meal.SelectedItem is not string m||!double.TryParse(quantity.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out double q))throw new ArgumentException("Choose a serving and enter a positive quantity.");
            var n=plan.Calculate(s,q);SelectedServing=s;Quantity=q;Meal=m;
            calories.Text=$"{F(n.Calories)} Calories";var data=n.Values();
            for(int i=0;i<data.Length;i++)values[i].Text=F(data[i])+(data[i].HasValue?Units[i]:"");
            advice.Text=profile.Enabled?HealthAdvisor.Format(HealthAdvisor.Evaluate(profile,HealthIntegration.Convert(n),foodName:plan.Original.Name))+"\n\n"+HealthAdvisor.Disclaimer:"";
            error.Text="";apply.IsEnabled=true;return true;
        }catch(ArgumentException ex){error.Text=ex.Message;calories.Text="— Calories";foreach(var v in values)v.Text="—";advice.Text="";apply.IsEnabled=false;return false;}
    }
}
