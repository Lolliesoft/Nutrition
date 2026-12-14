using CalorieContext.Core;

namespace CalorieContext.Mobile;

public partial class CustomFoodReviewPage : ContentPage
{
    private readonly CustomFoodReviewItem[] items;
    private readonly Action<IReadOnlyDictionary<Guid, CustomFoodChoice>> confirm;
    private CustomFoodReviewItem? current;
    private bool closing;

    internal CustomFoodReviewPage(IReadOnlyList<CustomFoodChange> changes, IReadOnlyDictionary<Guid, CustomFoodChoice>? previous,
        Action<IReadOnlyDictionary<Guid, CustomFoodChoice>> confirm)
    {
        this.confirm = confirm;
        items = changes.Select(change => new CustomFoodReviewItem(change, "Android", "Windows",
            previous?.GetValueOrDefault(change.Incoming.Id)?.UseIncoming ?? (change.Kind != CustomFoodChangeKind.Update))).ToArray();
        InitializeComponent();
        Foods.ItemsSource = items.Select(item => item.Name).ToArray();
        Foods.SelectedIndex = 0;
    }

    private void FoodChanged(object? sender, EventArgs e)
    {
        if (Foods.SelectedIndex < 0) return;
        var item = items[Foods.SelectedIndex];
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
            confirm(items.ToDictionary(item => item.Change.Incoming.Id, item => new CustomFoodChoice(item.Change, item.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
