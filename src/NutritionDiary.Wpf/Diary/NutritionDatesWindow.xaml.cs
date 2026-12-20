using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class NutritionDatesWindow : Window
{
    internal MonthWindow? Choice { get; private set; }

    internal NutritionDatesWindow(Window? owner, MonthWindow range)
    {
        InitializeComponent();
        Owner = owner;
        ShowDates(range);
    }

    private static DateOnly Get(DatePicker picker) => picker.SelectedDate is DateTime value
        ? DateOnly.FromDateTime(value) : throw new ArgumentException("Choose all four dates.");

    private void ShowDates(MonthWindow range)
    {
        StartA.SelectedDate = range.Start.ToDateTime(TimeOnly.MinValue);
        EndA.SelectedDate = range.End.ToDateTime(TimeOnly.MinValue);
        StartB.SelectedDate = (range.Previous ?? range.Start).ToDateTime(TimeOnly.MinValue);
        EndB.SelectedDate = (range.PreviousEnd ?? range.End).ToDateTime(TimeOnly.MinValue);
        Message.SetResourceReference(ForegroundProperty, "MutedText");
        Message.Text = "Both end dates count. Each period can cover up to 366 days.";
    }

    private void Reset(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Recent(object sender, RoutedEventArgs e) =>
        ShowDates(MonthWindow.Recent(DateOnly.FromDateTime(DateTime.Today), int.Parse((string)((Button)sender).Tag)));

    private void WholeMonths(object sender, RoutedEventArgs e) => ReadDates(true);
    private void Apply(object sender, RoutedEventArgs e) => ReadDates(false);

    private void ReadDates(bool fullMonths)
    {
        try
        {
            Keyboard.ClearFocus();
            var a = Get(StartA);
            var b = Get(StartB);
            if (fullMonths)
            {
                ShowDates(MonthWindow.FullMonths(a, b));
                return;
            }
            Choice = MonthWindow.Custom(a, Get(EndA), b, Get(EndB));
            DialogResult = true;
        }
        catch (ArgumentException ex)
        {
            Message.SetResourceReference(ForegroundProperty, "DangerText");
            Message.Text = ex.Message;
        }
    }
}
