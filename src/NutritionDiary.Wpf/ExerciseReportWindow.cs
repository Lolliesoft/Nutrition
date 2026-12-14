using System.Windows;
using System.Windows.Controls;
namespace NutritionDiary.Wpf;
public sealed record ExerciseReportRow(string Date,double Minutes,double? Logged,double Active);
public sealed class ExerciseReportWindow : Window
{
    public ExerciseReportWindow(Window owner,List<ExerciseReportRow> rows)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        Owner=owner;Title="Exercise report — seven days";Width=620;Height=410;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        var panel=new DockPanel{Margin=new Thickness(15)};Content=panel;
        var header=new TextBlock{Text=$"Seven-day totals: {rows.Sum(x=>x.Minutes):0.##} min • {rows.Sum(x=>x.Logged):0.##} logged Calories • {rows.Sum(x=>x.Active):0.##} active Calories",FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        var foot=new StackPanel();DockPanel.SetDock(foot,Dock.Bottom);foot.Children.Add(new TextBlock{Text="Active values are estimated or reported. Total/unknown-basis exercise is excluded from active totals. Dates end on the selected diary date.",TextWrapping=TextWrapping.Wrap});var close=new Button{Content="Close",IsCancel=true,HorizontalAlignment=HorizontalAlignment.Right};foot.Children.Add(close);panel.Children.Add(foot);
        var grid=new DataGrid{ItemsSource=rows,AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false};
        foreach(var (title,binding) in new[]{("Date","Date"),("Minutes","Minutes"),("Logged Calories","Logged"),("Active Calories","Active")})grid.Columns.Add(new DataGridTextColumn{Header=title,Binding=new System.Windows.Data.Binding(binding){StringFormat=binding=="Date"?null:"0.##",TargetNullValue="—"},Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
        panel.Children.Add(grid);
    }
}
