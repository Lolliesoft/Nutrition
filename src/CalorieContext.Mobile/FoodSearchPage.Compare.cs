namespace CalorieContext.Mobile;

public partial class FoodSearchPage
{
    private readonly List<FoodChoice> comparisonFoods = new(2);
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
        SetChoice(RemoveFirst, 0);
        SetChoice(RemoveSecond, 1);
        void SetChoice(Button button, int index)
        {
            button.IsVisible = index < comparisonFoods.Count;
            if (!button.IsVisible) return;
            var food = comparisonFoods[index];
            button.Text = "×  " + (food.Product?.Provenance.FdcId is int id ? $"FDC {id}" : food.Name);
            SemanticProperties.SetDescription(button, $"Remove {food.Name}, {food.Source}");
        }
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

    private async void CompareFoodClicked(object? sender, EventArgs e)
    {
        if (!comparing || sender is not Button { CommandParameter: FoodSearchResult result }) return;
        if (result.Offline is { } group) await OpenPackedProductAsync(group);
        else ToggleComparisonFood(result);
    }

    private void RemoveChoiceClicked(object? sender, EventArgs e)
    {
        int index = sender == RemoveFirst ? 0 : 1;
        if (index >= comparisonFoods.Count) return;
        var key = comparisonFoods[index].Key;
        comparisonFoods.RemoveAt(index);
        if (Results.ItemsSource is IEnumerable<FoodSearchResult> items)
            foreach (var item in items.Where(item => item.FavoriteKey == key)) item.SetCompared(false);
        UpdateComparisonSelection();
    }

    private void ToggleComparisonFood(FoodSearchResult result)
    {
        if (!comparing || result.AsChoice() is not { } choice)
            return;
        int index = comparisonFoods.FindIndex(food => food.Key == choice.Key);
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
            await OpenPageAsync(() => new FoodComparisonPage(diary, Day, ChosenMeal, destination, comparisonFoods[0], comparisonFoods[1]));
    }
}
