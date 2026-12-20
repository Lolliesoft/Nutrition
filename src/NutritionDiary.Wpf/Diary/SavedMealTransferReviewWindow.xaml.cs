using System.Windows;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class SavedMealTransferReviewWindow : Window
{
    private readonly SavedMealReviewItem[] items;

    internal SavedMealTransferReviewWindow(Window owner, IReadOnlyList<SavedMealChange> changes, IReadOnlyDictionary<Guid, SavedMealChoice>? previous)
    {
        InitializeComponent();
        Owner = owner;
        items = changes.Select(change => new SavedMealReviewItem(change, "Windows", "Android",
            previous?.GetValueOrDefault(change.Incoming.Id)?.UseIncoming ??
            (change.Kind != SavedMealChangeKind.Update && change.DestinationName == change.Incoming.Meal.Name))).ToArray();
        Meals.ItemsSource = items;
        Meals.SelectedIndex = 0;
    }

    internal IReadOnlyDictionary<Guid, SavedMealChoice> Choices { get; private set; } = new Dictionary<Guid, SavedMealChoice>();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choices = items.ToDictionary(item => item.Change.Incoming.Id, item => new SavedMealChoice(item.Change, item.SelectedIndex == 1));
        DialogResult = true;
    }
}
