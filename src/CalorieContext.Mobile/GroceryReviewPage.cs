using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class GroceryReviewPage : ContentPage
{
    private readonly Button apply = new() { AutomationId = "ApplyPantryReview" };
    private readonly List<(GrocerySuggestion Suggestion, CheckBox Check, Entry Amount)> rows = [];
    private bool saving;

    internal GroceryReviewPage(DiaryStore diary, GroceryReview review)
    {
        Title = "Pantry review";
        HideSoftInputOnTapped = true;
        var content = new VerticalStackLayout { Spacing = 10 };
        content.Add(new Label { Text = review.Week.DateRange, FontAttributes = FontAttributes.Bold, FontSize = 19 });
        content.Add(new Label { Text = "Choose changes to this shopping list. Planned amounts use matching stock first. Past-date batches are excluded." });
        var suggestions = review.Suggestions();
        if (suggestions.Length == 0)
            content.Add(Caption("No changes suggested. Already listed groceries, edited quantities and ambiguous matches stay as they are."));
        if (suggestions.Any(s => s.Planned == null))
            content.Add(Caption("Restock aims for twice your low-stock level. With no level, the starting amount is one unit. Adjust before applying."));
        foreach (var suggestion in suggestions)
        {
            var heading = new Label { Text = $"{suggestion.Heading} · {suggestion.Aisle}", FontSize = 13, FontAttributes = FontAttributes.Bold };
            heading.SetDynamicResource(Label.TextColorProperty, "Accent");
            var check = new CheckBox { VerticalOptions = LayoutOptions.Center, MinimumWidthRequest = 44 };
            SemanticProperties.SetDescription(check, $"{suggestion.Heading} · {suggestion.Name}");
            check.CheckedChanged += (_, _) => Update();
            var body = new VerticalStackLayout { Spacing = 4 };
            body.Add(heading);
            body.Add(new Label { Text = suggestion.Name, FontAttributes = FontAttributes.Bold, FontSize = 17 });
            body.Add(Caption(suggestion.Detail));
            var amount = new Entry { Text = suggestion.Buy.ToString("G12"), Keyboard = Keyboard.Numeric, MinimumWidthRequest = 80 };
            SemanticProperties.SetDescription(amount, $"Buy {suggestion.Name} in {suggestion.Unit}");
            if (!suggestion.Covered)
            {
                var quantity = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
                quantity.Add(new Label { Text = "Buy", VerticalOptions = LayoutOptions.Center });
                quantity.Add(amount, 1);
                quantity.Add(new Label { Text = suggestion.UnitText, VerticalOptions = LayoutOptions.Center, MaximumWidthRequest = 96 }, 2);
                body.Add(quantity);
            }
            var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 6 };
            row.Add(check);
            row.Add(body, 1);
            var card = new Border { Padding = new Thickness(4, 12, 14, 12), StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 }, Content = row };
            card.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
            content.Add(card);
            rows.Add((suggestion, check, amount));
        }
        var page = new Grid { Padding = new Thickness(16, 10, 16, 12), RowSpacing = 8,
            RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        page.Add(new ScrollView { Content = content });
        apply.Clicked += async (_, _) =>
        {
            if (saving) return;
            var changes = new Dictionary<GrocerySuggestion, double>();
            foreach (var (suggestion, check, amount) in rows.Where(row => row.Check.IsChecked))
            {
                double parsed = 0;
                if (!suggestion.Covered && (!Nutrition.TryParseAmount(amount.Text, out parsed) || parsed <= 0))
                {
                    await DisplayAlertAsync("Check amount", $"Enter a positive quantity for {suggestion.Name}.", "OK");
                    amount.Focus();
                    return;
                }
                changes.Add(suggestion, parsed);
            }
            saving = true;
            page.IsEnabled = false;
            try
            {
                if (!await Task.Run(() => diary.TryApplyGroceries(review, changes)))
                    await DisplayAlertAsync("List or stock changed", "Nothing was applied. Reopen Pantry review to check the latest amounts.", "OK");
                await Navigation.PopAsync();
            }
            catch (Exception ex) when (ex is SqliteException or InvalidDataException)
            {
                await DisplayAlertAsync("Shopping list", "Couldn’t apply these changes. Please try again.", "OK");
            }
            finally { saving = false; page.IsEnabled = true; }
        };
        page.Add(apply, 0, 1);
        Content = page;
        Update();
    }

    private void Update()
    {
        int count = rows.Count(r => r.Check.IsChecked);
        apply.IsVisible = rows.Count > 0;
        apply.IsEnabled = count > 0;
        apply.Text = count == 0 ? "Select changes" : $"Update shopping list ({count})";
    }

    private static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }
}
