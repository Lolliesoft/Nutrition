using System.Globalization;
using System.Windows;
using System.Windows.Controls;
namespace NutritionDiary.Wpf;
public sealed class CopyDateDialog : Window
{
    readonly DatePicker picker;
    public DateTime SourceDate => picker.SelectedDate!.Value.Date;
    public CopyDateDialog(Window owner,DateTime destination)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        Owner=owner;Title="Copy food diary";Width=440;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        var body=new StackPanel{Margin=new Thickness(16)};
        body.Children.Add(new TextBlock{Text=$"Copy food entries to {destination:dddd, dd MMM yyyy}",FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        body.Children.Add(new TextBlock{Text="Choose the date to copy from:",Margin=new Thickness(0,12,0,2)});
        picker=new DatePicker{SelectedDate=destination.Date.AddDays(-1),SelectedDateFormat=DatePickerFormat.Long,Language=System.Windows.Markup.XmlLanguage.GetLanguage("en-CA"),HorizontalAlignment=HorizontalAlignment.Stretch};
        body.Children.Add(picker);body.Children.Add(new TextBlock{Text="Food entries are appended to the selected diary day. Existing entries are not overwritten. Exercises and water are not copied.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,8)});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var cancel=new Button{Content="Cancel",IsCancel=true};var copy=new Button{Content="Copy foods",IsDefault=true};
        copy.Click+=(_,_)=>{if(!DateTime.TryParse(picker.Text,CultureInfo.GetCultureInfo("en-CA"),DateTimeStyles.None,out var date)||picker.SelectedDate is null||date.Date!=picker.SelectedDate.Value.Date||date.Date==destination.Date){MessageBox.Show(this,"Choose a valid date different from the destination.","Copy food diary");return;}DialogResult=true;};
        buttons.Children.Add(cancel);buttons.Children.Add(copy);body.Children.Add(buttons);Content=body;
    }
}
