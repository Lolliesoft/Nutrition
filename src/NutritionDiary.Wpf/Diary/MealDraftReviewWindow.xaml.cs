using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class MealDraftReviewWindow : Window
{
    private readonly MealDraftReviewItem[] items;

    internal MealDraftReviewWindow(Window owner, IReadOnlyList<MealDraftChange> changes, IReadOnlyDictionary<DateOnly, MealDraftChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        items = changes.Select(change => new MealDraftReviewItem(change, "Windows", "Android",
            previous?.GetValueOrDefault(change.Day)?.UseIncoming ?? change.CanAdd)).ToArray();
        Dates.ItemsSource = items;
        Dates.SelectedIndex = 0;
    }

    internal IReadOnlyDictionary<DateOnly, MealDraftChoice> Choices { get; private set; } = new Dictionary<DateOnly, MealDraftChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = items.ToDictionary(item => item.Change.Day, item => new MealDraftChoice(item.Change, item.SelectedIndex == 1));
        DialogResult = true;
    }
}
