using System.Windows;

namespace NutritionDiary.Wpf;

internal partial class ScheduleConfirmWindow : Window
{
    internal ScheduleConfirmWindow(Window? owner, CalendarEdits change)
    {
        InitializeComponent();
        Owner = owner;
        Heading.Text = change.Title;
        Scope.Text = change.Detail;
        var edits = change.Revision.Edits;
        Counts.Text = $"{edits.Count(e => e.Week)} weeks · {edits.Count(e => !e.Week)} custom days";
        Changes.ItemsSource = edits;
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
