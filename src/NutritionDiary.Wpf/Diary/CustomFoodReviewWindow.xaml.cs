using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class CustomFoodReviewWindow : Window
{
    private readonly CustomFoodReviewItem[] items;

    internal CustomFoodReviewWindow(Window owner, IReadOnlyList<CustomFoodChange> changes, IReadOnlyDictionary<Guid, CustomFoodChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        items = changes.Select(change => new CustomFoodReviewItem(change, "Windows", "Android",
            previous?.GetValueOrDefault(change.Incoming.Id)?.UseIncoming ?? (change.Kind != CustomFoodChangeKind.Update))).ToArray();
        Foods.ItemsSource = items;
        Foods.SelectedIndex = 0;
    }

    internal IReadOnlyDictionary<Guid, CustomFoodChoice> Choices { get; private set; } = new Dictionary<Guid, CustomFoodChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = items.ToDictionary(item => item.Change.Incoming.Id, item => new CustomFoodChoice(item.Change, item.SelectedIndex == 1));
        DialogResult = true;
    }
}
