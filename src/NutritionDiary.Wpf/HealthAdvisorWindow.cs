using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CalorieSoft.Core;
namespace NutritionDiary.Wpf;
internal static class HealthIntegration
{
    public static HealthNutrition Convert(Nutrients n)=>new(n.Calories,n.SatFat,n.Sodium,n.Sugar,n.Calcium,n.Fiber,n.Fat,n.Protein);
    public static string ProfilePath(string diaryPath)=>Path.Combine(Path.GetDirectoryName(diaryPath)!,"health-profile.json");
    public static HealthProfile Load(string diaryPath)=>File.Exists(ProfilePath(diaryPath))?JsonSerializer.Deserialize<HealthProfile>(File.ReadAllText(ProfilePath(diaryPath)))??new():new();
    public static void Save(string diaryPath,HealthProfile p){var path=ProfilePath(diaryPath);var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(temp,JsonSerializer.Serialize(p));File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
}
internal sealed class HealthAdvisorWindow : Window
{
    public HealthProfile Profile {get;private set;}
    readonly CheckBox liver,stones,digestive;
    readonly ComboBox stone;
    readonly TextBox sodium,fat,calcium;
    readonly TextBlock preview,error;
    readonly Nutrients total;
    readonly Nutrients? selected;
    readonly string? selectedName;
    readonly int water;
    public HealthAdvisorWindow(Window owner,HealthProfile profile,Nutrients total,int water,string date,Nutrients? selected,string? selectedName)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        Profile=profile;this.total=total;this.water=water;this.selected=selected;this.selectedName=selectedName;
        Owner=owner;Title="CalorieSoft — Health Advisor";Width=680;Height=760;MaxHeight=SystemParameters.WorkArea.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        var root=new DockPanel{Margin=new Thickness(16)};var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(actions,Dock.Bottom);root.Children.Add(actions);
        var save=new Button{Content="Save health profile",IsDefault=true};save.SetResourceReference(StyleProperty,"Primary");actions.Children.Add(save);actions.Children.Add(new Button{Content="Cancel",IsCancel=true});
        var panel=new StackPanel();root.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});Content=root;
        void Label(string s,bool heading=false)=>panel.Children.Add(new TextBlock{Text=s,TextWrapping=TextWrapping.Wrap,FontWeight=heading?FontWeights.SemiBold:FontWeights.Normal,FontSize=heading?17:13,Margin=new Thickness(0,6,0,3)});
        CheckBox Check(string text,bool value){var b=new CheckBox{Content=text,IsChecked=value,Margin=new Thickness(0,4,0,4)};panel.Children.Add(b);return b;}
        TextBox Field(string label,double? value){Label(label);var t=new TextBox{Text=value?.ToString(CultureInfo.CurrentCulture)??"",Width=180,HorizontalAlignment=HorizontalAlignment.Left};panel.Children.Add(t);return t;}
        Label("My health profile",true);Label("Optional, stored locally. Enable only the conditions you want guidance for.");
        liver=Check("Fatty liver (MASLD / NAFLD)",profile.Liver);stones=Check("Kidney stones",profile.Stones);digestive=Check("Digestive tolerance",profile.Digestive);
        Label("Stone composition (if known)");stone=new ComboBox{ItemsSource=Enum.GetValues<StoneType>(),SelectedItem=profile.Stone};panel.Children.Add(stone);
        Label("Personal daily targets — optional, use your clinician's advice",true);
        sodium=Field("Sodium budget (mg)",profile.SodiumBudget);fat=Field("Saturated fat budget (g)",profile.SaturatedFatBudget);calcium=Field("Dietary calcium target (mg)",profile.CalciumTarget);
        Label("No automatic fluid, weight-loss, oxalate or purine targets are imposed. A serving using 20% or more of a configured daily budget is flagged for review; this is a budget heuristic, not a medical cutoff.");
        Label($"Diary summary · {date}",true);Label($"Logged water: {water} cups (no medical fluid target assigned here).");
        preview=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,8)};panel.Children.Add(preview);
        error=new TextBlock{TextWrapping=TextWrapping.Wrap};
        error.SetResourceReference(TextBlock.ForegroundProperty,"DangerText");
        panel.Children.Add(error);
        Label("Evidence and limitations",true);Label(HealthAdvisor.Disclaimer);Label("NIDDK: fatty liver diet and kidney stone diet (see links below). Oxalate, purines and added sugar are not available from the existing nutrient schema.");
        foreach(var (title,url) in new[]{("NIDDK: fatty liver nutrition",HealthAdvisor.LiverSource),("NIDDK: kidney stone nutrition",HealthAdvisor.StoneSource)}){var b=new Button{Content=title,HorizontalAlignment=HorizontalAlignment.Left};b.Click+=(_,_)=>{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}catch(Exception ex){error.Text=ex.Message;}};panel.Children.Add(b);}
        void Update(){try{var candidate=Read();error.Text="";save.IsEnabled=true;preview.Text=!candidate.Enabled?"No health guidance enabled.":HealthAdvisor.Format(HealthAdvisor.Evaluate(candidate,HealthIntegration.Convert(total),true))+(selected is null?"":"\n\nSelected food / portion: "+selectedName+"\n\n"+HealthAdvisor.Format(HealthAdvisor.Evaluate(candidate,HealthIntegration.Convert(selected),foodName:selectedName)));}catch(ArgumentException ex){error.Text=ex.Message;save.IsEnabled=false;}}
        foreach(var b in new[]{liver,stones,digestive}){b.Checked+=(_,_)=>Update();b.Unchecked+=(_,_)=>Update();}stone.SelectionChanged+=(_,_)=>Update();foreach(var t in new[]{sodium,fat,calcium})t.TextChanged+=(_,_)=>Update();
        save.Click+=(_,_)=>{try{Profile=Read();DialogResult=true;}catch(ArgumentException ex){error.Text=ex.Message;}};Update();
    }
    static double? Target(TextBox t,string label){if(string.IsNullOrWhiteSpace(t.Text))return null;if(!double.TryParse(t.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var d)||!double.IsFinite(d)||d<=0)throw new ArgumentException($"Enter a positive {label} or leave it blank.");return d;}
    HealthProfile Read()=>new(liver.IsChecked==true,stones.IsChecked==true,digestive.IsChecked==true,stone.SelectedItem is StoneType s?s:StoneType.Unknown,Target(sodium,"sodium budget"),Target(fat,"saturated fat budget"),Target(calcium,"calcium target"));
}
