using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class FoodSearchPage
{
    private readonly ScanMeal? builder;
    private int reviewVersion;

    private async void BuildMealClicked(object? sender, EventArgs e)
    {
        if (opening) return;
        opening = true;
        SearchBox.Unfocus();
        try { await ScanMealPage.OpenAsync(this, diary, catalog, Day, ChosenMeal, destination); }
        finally { opening = false; }
    }

    private async void ReviewClicked(object? sender, EventArgs e)
    {
        if (!opening && builder != null) await Navigation.PopAsync();
    }

    private void AddPortion(RecipeIngredient ingredient)
    {
        if (builder != null) diary.UpdateScans(builder, [.. builder.Items, new ScanPortion(ingredient)]);
    }

    private bool IsSelected(FoodSearchResult result) => builder != null && result.AsIngredient() is { } ingredient
        && builder.Items.Any(p => p.Food == ingredient);

    private async void ToggleBuilderClicked(object? sender, EventArgs e)
    {
        if (opening || builder == null || sender is not Button { CommandParameter: FoodSearchResult result }
            || result.AsIngredient() is not { } ingredient) return;
        try
        {
            int index = builder.Items.FindLastIndex(p => p.Food == ingredient);
            if (index < 0) AddPortion(ingredient);
            else diary.UpdateScans(builder, builder.Items.Where((_, i) => i != index).ToArray());
            if (Results.ItemsSource is IEnumerable<FoodSearchResult> results)
                foreach (var row in results) row.MarkBuilderChoice(IsSelected(row));
            RefreshBuilder();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Meal Builder", "Couldn’t change this meal. Reopen Meal Builder to try again.", "OK");
        }
    }

    private async void RefreshBuilder()
    {
        if (builder == null) return;
        int request = ++reviewVersion;
        var entries = builder.Entries();
        BuilderMacros.Text = "Tap + for the listed portion or a food to adjust it.";
        BuilderExtras.IsVisible = false;
        BuilderReview.Text = entries.Length == 0 ? "Back to meal"
            : $"Review ({entries.Length}) · {Nutrition.FormatCalories(Nutrition.Total(entries).Calories)}";
        if (entries.Length == 0) return;
        try
        {
            var review = await Task.Run(() => diary.ReviewScans(entries, builder.Destination));
            if (request != reviewVersion) return;
            BuilderMacros.Text = review.Macros;
            BuilderExtras.Text = review.Nutrients;
            BuilderExtras.IsVisible = BuilderExtras.Text.Length > 0;
            if (review.Checks.Alerts.Count > 0) BuilderReview.Text += $" · {review.Checks.Alerts.Count} flagged";
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            if (request == reviewVersion) BuilderMacros.Text = "Reopen Meal Builder to check totals.";
        }
    }
}
