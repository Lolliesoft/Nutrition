using CalorieContext.Core;

namespace CalorieContext.Mobile;

public partial class MealDraftReviewPage : ContentPage
{
    private readonly MealDraftReviewItem[] items;
    private readonly Action<IReadOnlyDictionary<DateOnly, MealDraftChoice>> confirm;
    private MealDraftReviewItem? current;
    private bool closing;

    internal MealDraftReviewPage(IReadOnlyList<MealDraftChange> changes, IReadOnlyDictionary<DateOnly, MealDraftChoice>? previous,
        Action<IReadOnlyDictionary<DateOnly, MealDraftChoice>> confirm)
    {
        this.confirm = confirm;
        items = changes.Select(change => new MealDraftReviewItem(change, "Android", "Windows",
            previous?.GetValueOrDefault(change.Day)?.UseIncoming ?? change.CanAdd)).ToArray();
        InitializeComponent();
        Dates.ItemsSource = items.Select(item => item.DateLabel).ToArray();
        Dates.SelectedIndex = 0;
    }

    private void DateChanged(object? sender, EventArgs e)
    {
        if (Dates.SelectedIndex < 0) return;
        var item = items[Dates.SelectedIndex];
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
            confirm(items.ToDictionary(item => item.Change.Day, item => new MealDraftChoice(item.Change, item.SelectedIndex == 1)));
            await Navigation.PopAsync();
        }
        finally { closing = false; }
    }
}
