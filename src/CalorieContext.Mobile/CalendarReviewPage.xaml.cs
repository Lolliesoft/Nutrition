using CalorieContext.Core;

namespace CalorieContext.Mobile;

public partial class CalendarReviewPage : ContentPage
{
    private readonly CalendarReviewRow[] rows;
    private readonly Action<IReadOnlyList<CalendarChoice>> confirm;

    internal CalendarReviewPage(CalendarDifference[] changes, IReadOnlyList<CalendarChoice>? previous,
        Action<IReadOnlyList<CalendarChoice>> confirm)
    {
        this.confirm = confirm;
        rows = CalendarReviewRow.Make(changes, previous);
        InitializeComponent();
        Rows.ItemsSource = rows;
    }

    private async void ConfirmClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { IsEnabled: true } button) return;
        button.IsEnabled = false;
        confirm(CalendarReviewRow.Decisions(rows));
        await Navigation.PopAsync();
    }
}
