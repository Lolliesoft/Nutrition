using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class CalendarReviewWindow : Window
{
    private readonly CalendarReviewRow[] rows;
    internal CalendarReviewWindow(Window? owner, CalendarDifference[] changes, IReadOnlyList<CalendarChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        rows = CalendarReviewRow.Make(changes, previous);
        Rows.ItemsSource = rows;
    }

    internal CalendarChoice[] Choices => CalendarReviewRow.Decisions(rows);

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
