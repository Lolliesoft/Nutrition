using System.Windows;
using System.Windows.Controls;
namespace NutritionDiary.Wpf;
public sealed class InputDialog : Window
{
    readonly Dictionary<string,TextBox> fields=new();
    public InputDialog(Window owner,string title,IEnumerable<(string Key,string Label,string Value)> inputs)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        Owner=owner;Title=title;Width=470;SizeToContent=SizeToContent.Height;MaxHeight=owner.ActualHeight-30;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;
        var outer=new DockPanel{Margin=new Thickness(16)};var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(buttons,Dock.Bottom);var cancel=new Button{Content="Cancel",IsCancel=true};var ok=new Button{Content="Save",IsDefault=true};ok.Click+=(_,_)=>DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(ok);outer.Children.Add(buttons);
        var body=new StackPanel();foreach(var (key,label,value) in inputs){body.Children.Add(new TextBlock{Text=label,Margin=new Thickness(3,6,3,0)});var tb=new TextBox{Text=value};fields.Add(key,tb);body.Children.Add(tb);}outer.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});Content=outer;
    }
    public string Get(string key)=>fields[key].Text.Trim();

    internal void FocusFieldOnLoad(string key)
    {
        var field = fields[key];
        Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
    }
}
