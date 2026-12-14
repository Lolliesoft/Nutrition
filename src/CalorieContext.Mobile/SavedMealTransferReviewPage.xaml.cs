using CalorieContext.Core;

namespace CalorieContext.Mobile;

public partial class SavedMealTransferReviewPage : ContentPage
{
    private readonly SavedMealReviewItem[] items;
    private readonly Action<IReadOnlyDictionary<Guid, SavedMealChoice>> confirm;
    private SavedMealReviewItem? current;
    private bool closing;

    internal SavedMealTransferReviewPage(IReadOnlyList<SavedMealChange> changes, IReadOnlyDictionary<Guid, SavedMealChoice>? previous,
        Action<IReadOnlyDictionary<Guid, SavedMealChoice>> confirm)
    {
        this.confirm = confirm;
        items = changes.Select(change => new SavedMealReviewItem(change, "Android", "Windows",
            previous?.GetValueOrDefault(change.Incoming.Id)?.UseIncoming ??
            (change.Kind != SavedMealChangeKind.Update && change.DestinationName == change.Incoming.Meal.Name))).ToArray();
        InitializeComponent();
        Meals.ItemsSource = items.Select(item => item.Name).ToArray();
        Meals.SelectedIndex = 0;
    }

    private void MealChanged(object? sender, EventArgs e)
    {
        if (Meals.SelectedIndex < 0) return;
        var item = items[Meals.SelectedIndex];
        current = null;
        BindableLayout.SetItemsSource(Comparison, item.Comparison);
        Choice.ItemsSource = item.Options;
        Choice.SelectedIndex = item.SelectedIndex;
        current = item;
    }

    private void ChoiceChanged(object? sender, EventArgs e)
    {
        if (current is not null && Choice.SelectedIndex >= 0)
            current.SelectedIndex = Choice.SelectedIndex;
    }

    private async void ConfirmClicked(object? sender, EventArgs e)
    {
        if (closing) return;
        closing = true;
        try
        {
            confirm(items.ToDictionary(item => item.Change.Incoming.Id, item => new SavedMealChoice(item.Change, item.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
