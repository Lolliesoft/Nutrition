using CalorieContext.Core;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
namespace NutritionDiary.Wpf;
public sealed class ActivityDialog : Window
{
    readonly TextBox minutes=new(){Text="30"}, calories=new(), weight=new(), rate=new();
    readonly ComboBox method=new();
    readonly TextBlock info=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3,8,3,8)};
    readonly StackPanel weightPanel=new(),ratePanel=new();
    readonly ActivityMet? met;
    readonly Button ok=new(){Content="Save exercise",IsDefault=true};
    sealed record Option(string Key,string Label){public override string ToString()=>Label;}
    string Method=> (method.SelectedItem as Option)?.Key??"unspecified";
    public double Minutes {get;private set;}
    public double Calories {get;private set;}
    public string EnergyMethod {get;private set;}="unspecified";
    public double? EstimateWeight {get;private set;}
    public double? EstimateRate {get;private set;}
    public double? EstimateMet {get;private set;}
    static string Format(double n)=>n.ToString("R",CultureInfo.CurrentCulture);
    static bool Valid(string text,out double result)=>double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out result)&&double.IsFinite(result)&&result>=0;
    public ActivityDialog(Window owner,Activity a,double? defaultWeight=null,Exercise? existing=null,double? initialMinutes=null,double? initialCalories=null)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        info.SetResourceReference(TextBlock.ForegroundProperty,"MutedText");
        met=existing?.Method=="met"&&existing.Met is double m ? new(m,"saved","Previously saved MET estimate","https://pacompendium.com/adult-compendium/") : a.IsCustom?null:ExerciseMetCatalog.Find(a.Name);
        Owner=owner;Title=existing is null?"Add exercise":"Edit exercise";Width=510;SizeToContent=SizeToContent.Height;MaxHeight=SystemParameters.WorkArea.Height-40;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;
        var outer=new DockPanel{Margin=new Thickness(18)};Content=outer;
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(buttons,Dock.Bottom);buttons.Children.Add(new Button{Content="Cancel",IsCancel=true});buttons.Children.Add(ok);outer.Children.Add(buttons);
        var body=new StackPanel();outer.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        body.Children.Add(new TextBlock{Text=a.Name,FontWeight=FontWeights.Bold,FontSize=17,TextWrapping=TextWrapping.Wrap});
        void Field(Panel panel,string label,Control input){panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(3,8,3,0),TextWrapping=TextWrapping.Wrap});panel.Children.Add(input);}
        Field(body,"Duration (minutes)",minutes);Field(body,"Calorie source / basis",method);
        method.Items.Add(new Option("unspecified","Manual / total or unknown basis (no budget credit)"));
        method.Items.Add(new Option(ActivityDiaryTransfer.UnavailableEnergy,"Duration only"));
        method.Items.Add(new Option("manual-active","Manual active Calories"));method.Items.Add(new Option("device-active","Device-reported active Calories"));
        if(met!=null)method.Items.Add(new Option("met","Estimate active Calories using MET and weight"));
        if((a.IsCustom&&a.Rate.HasValue)||existing?.Method=="custom-active")method.Items.Add(new Option("custom-active","Custom active Calories/min rate"));
        Field(weightPanel,"Body weight for estimate (lb; confirm for this activity)",weight);body.Children.Add(weightPanel);
        Field(ratePanel,"Active Calories per minute (confirm this excludes resting energy)",rate);body.Children.Add(ratePanel);
        Field(body,"Logged exercise Calories",calories);body.Children.Add(info);
        minutes.Text=Format(existing?.Minutes??initialMinutes??30);
        if((existing?.LoggedCalories??initialCalories) is double c)calories.Text=Format(c);
        if((existing?.Weight??defaultWeight) is double w)weight.Text=Format(w);
        if((existing?.Rate??(a.IsCustom?a.Rate:null)) is double r)rate.Text=Format(r);
        string preferred=existing?.Method??(initialCalories.HasValue?"unspecified":met!=null&&defaultWeight is >0?"met": "unspecified");
        method.SelectedItem=method.Items.OfType<Option>().FirstOrDefault(x=>x.Key==preferred)??method.Items[0];
        minutes.TextChanged+=(_,_)=>Update();weight.TextChanged+=(_,_)=>Update();rate.TextChanged+=(_,_)=>Update();method.SelectionChanged+=(_,_)=>Update();Update();
        ok.Click+=(_,_)=>{if(!Valid(minutes.Text,out var duration)||duration<=0){MessageBox.Show(this,"Enter a positive duration.");return;}
            double burned=0;
            if(Method!=ActivityDiaryTransfer.UnavailableEnergy&&!Valid(calories.Text,out burned)){MessageBox.Show(this,"Enter nonnegative Calories.");return;}
            if(Method=="met"&&(!Valid(weight.Text,out var w2)||w2<=0)){MessageBox.Show(this,"Enter a positive weight.");return;}
            if(Method=="custom-active"&&!Valid(rate.Text,out _)){MessageBox.Show(this,"Enter a nonnegative active rate.");return;}
            Minutes=duration;Calories=burned;EnergyMethod=Method;EstimateWeight=Method=="met"?double.Parse(weight.Text,CultureInfo.CurrentCulture):null;EstimateRate=Method=="custom-active"?double.Parse(rate.Text,CultureInfo.CurrentCulture):null;EstimateMet=Method=="met"?met?.Value:null;DialogResult=true;};
    }
    void Update()
    {
        string mode=Method;weightPanel.Visibility=mode=="met"?Visibility.Visible:Visibility.Collapsed;ratePanel.Visibility=mode=="custom-active"?Visibility.Visible:Visibility.Collapsed;
        bool auto=mode is "met" or "custom-active";
        bool durationOnly=mode==ActivityDiaryTransfer.UnavailableEnergy;
        calories.IsReadOnly=auto||durationOnly;
        if(durationOnly)calories.Clear();
        double? computed=null;
        if(auto&&Valid(minutes.Text,out var m)&&m>0){if(mode=="met"&&met!=null&&Valid(weight.Text,out var w))computed=EnergyBalance.Estimate(met.Value,w,m);else if(mode=="custom-active"&&Valid(rate.Text,out var r))computed=EnergyBalance.Known(m*r);}
        if(auto)calories.Text=computed is double v?Math.Round(v,2).ToString("0.##",CultureInfo.CurrentCulture):"";
        info.Text=mode switch {ActivityDiaryTransfer.UnavailableEnergy=>"Save the duration with Calories unavailable.","met"=>$"Estimated active energy, not a measurement. 2024 Adult Compendium MET {met?.Value:0.##}, code {met?.Code}; {met?.Assumption}. {met?.Source}\nActual expenditure varies. Choose manual active or device active to override.","custom-active"=>"Estimated from your confirmed active rate. Not a measured value.","device-active"=>"Enter active Calories from your device, not total Calories. Do not log the same activity twice.","manual-active"=>"Enter only energy above resting expenditure. This can affect your optional calorie budget.",_=>"Enter the reported value. Total/unknown-basis Calories are shown in net logged Calories but excluded from budget credits. Unverified legacy rates are never used."};
    }
}
