namespace CalorieContext.Mobile;

public partial class FoodSearchPage
{
    private readonly List<CatalogFood> comparisonFoods = new(2);
    private bool comparing;

    private void RefreshComparisonControls()
    {
        CompareModeButton.IsVisible = scope == FoodScope.All && !UsesUsdaOnline && ingredientSelected is null;
        if (!CompareModeButton.IsVisible)
        {
            comparing = false;
            comparisonFoods.Clear();
        }
        CompareModeButton.Text = comparing ? "Cancel" : "Compare";
        SemanticProperties.SetDescription(CompareModeButton, comparing ? "Cancel food comparison" : "Select foods to compare");
        CompareControls.IsVisible = comparing;
        FoodActions.IsVisible = ingredientSelected is null && !comparing;
        UpdateComparisonSelection();
    }

    private void UpdateComparisonSelection()
    {
        CompareSelection.Text = comparisonFoods.Count == 0 ? "Select two foods."
            : $"{comparisonFoods.Count} of 2 selected";
        ReviewComparisonButton.IsEnabled = comparisonFoods.Count == 2;
    }

    private async void CompareModeClicked(object? sender, EventArgs e)
    {
        if (!initialized || opening || !CompareModeButton.IsVisible)
            return;
        comparing = !comparing;
        comparisonFoods.Clear();
        SearchBox.Unfocus();
        Results.ItemsSource = null;
        await RefreshResultsAsync();
    }

    private void CompareFoodClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: FoodSearchResult result })
            ToggleComparisonFood(result);
    }

    private void ToggleComparisonFood(FoodSearchResult result)
    {
        if (!comparing || result is not { IsComparisonChoice: true, Catalog: { } choice })
            return;
        int index = comparisonFoods.FindIndex(food => food.Id == choice.Id);
        if (index >= 0)
            comparisonFoods.RemoveAt(index);
        else if (comparisonFoods.Count < 2)
            comparisonFoods.Add(choice);
        else
        {
            CompareSelection.Text = "Deselect a food to change your choices.";
            SemanticScreenReader.Default.Announce(CompareSelection.Text);
            return;
        }
        result.SetCompared(index < 0);
        UpdateComparisonSelection();
    }

    private async void ReviewComparisonClicked(object? sender, EventArgs e)
    {
        if (comparing && comparisonFoods.Count == 2)
            await OpenPageAsync(() => new FoodComparisonPage(diary, Day, meal, destination, comparisonFoods[0], comparisonFoods[1]));
    }
}
