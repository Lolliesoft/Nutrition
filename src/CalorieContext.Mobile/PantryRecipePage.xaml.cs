using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class PantryRecipePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly MealPlanWeek week;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private Recipe recipe;
    private PantryRecipeIndex? stock;
    private DiaryDaySummary? plan;
    private PantryRecipeMatch? match;
    private bool viewList;
    private bool busy;
    private int loadVersion;

    internal PantryRecipePage(DiaryStore diary, FoodCatalog catalog, DateOnly day, string? meal,
        EntryDestination destination, PantryRecipeMatch initial)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        week = MealPlanWeek.Containing(day);
        recipe = initial.Recipe;
        InitializeComponent();
        if (destination == EntryDestination.Draft)
        {
            PlanHeading.Text = $"Day totals if added · {day:MMM d}";
            OpenRecipe.Text = "Review draft";
        }
        SetServings(initial.Servings);
        Amount.TextChanged += (_, _) => UpdatePortion();
    }

    private bool IsTop => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ReloadAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private async Task ReloadAsync()
    {
        int request = ++loadVersion;
        match = null;
        stock = null;
        PlanCard.IsVisible = false;
        Summary.Text = "Checking your pantry…";
        BindableLayout.SetItemsSource(Ingredients, null);
        Cook.IsEnabled = OpenRecipe.IsEnabled = Shop.IsEnabled = false;
        Message.Text = "";
        try
        {
            var snapshot = await Task.Run(() => diary.ReadPantryRecipes(DateOnly.FromDateTime(DateTime.Today),
                destination == EntryDestination.Draft ? day : null));
            if (request != loadVersion)
                return;
            if (snapshot.Recipes.FirstOrDefault(item => item.Id == recipe.Id) is not Recipe current)
            {
                Summary.Text = "This recipe is no longer available.";
                return;
            }
            recipe = current;
            stock = snapshot.Stock;
            plan = snapshot.Plan;
            RecipeName.Text = recipe.Name;
            YieldLabel.Text = $"Full batch · {recipe.Yield}";
            UpdatePortion();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                Summary.Text = "Couldn’t check this recipe. Reopen it to retry.";
        }
    }

    private void SetServings(double servings)
    {
        string value = servings.ToString(CultureInfo.CurrentCulture);
        Amount.MaxLength = Math.Max(Amount.MaxLength, value.Length);
        Amount.Text = value;
    }

    private void SingleClicked(object? sender, EventArgs e) => SetServings(1);
    private void BatchClicked(object? sender, EventArgs e) => SetServings(recipe.Servings);

    private void UpdatePortion()
    {
        if (stock is null)
            return;
        match = null;
        if (ServingMeasurements.TryReadAmount(Amount.Text, recipe.Servings, out var count)
            && count is double servings && recipe.ScaleToServings(servings) is Recipe scaled)
        {
            match = stock.Match(recipe, servings, plan);
            var nutrition = match.Preview?.Portion ?? scaled.BatchNutrition;
            Energy.Text = $"{Nutrition.FormatCalories(nutrition.Calories)} for {match.Portions}";
            Summary.Text = match.Ready ? $"Ready · {match.Count}" : match.Count;
            Message.Text = match.Short > 0 ? $"Shopping list · {week.DateRange}"
                : match.Ready ? "All ingredients are on hand." : "Check the flagged ingredients in your pantry.";
        }
        else
        {
            Energy.Text = "";
            Summary.Text = "Enter a valid number of servings above zero.";
            Message.Text = "";
        }
        PlanCard.IsVisible = match?.Preview is not null;
        BindableLayout.SetItemsSource(Impact, match?.Preview?.Impact());
        BindableLayout.SetItemsSource(Ingredients, match?.Checks);
        viewList = match is { Short: 0 };
        Shop.Text = viewList ? "View list" : "Add missing";
        Cook.IsEnabled = Shop.IsEnabled = OpenRecipe.IsEnabled = match is not null;
    }

    private async void CookClicked(object? sender, EventArgs e) =>
        await OpenAsync(selected => new CookRecipePage(diary, recipe.Id, selected.Servings));

    private async void PlanClicked(object? sender, EventArgs e) =>
        await OpenAsync(selected => new RecipeMealPlanPage(diary, recipe, day, meal ?? "Lunch", selected.Servings));

    private async void RecipeClicked(object? sender, EventArgs e) =>
        await OpenAsync(selected => new EntryPage(diary, day, meal: meal, destination: destination,
            recipe: recipe, recipeCatalog: catalog, initialRecipeServings: selected.Servings));

    private async Task OpenAsync(Func<PantryRecipeMatch, ContentPage> create)
    {
        if (busy || match is not { } selected || !IsTop)
            return;
        busy = true;
        Amount.Unfocus();
        try { await Navigation.PushAsync(create(selected)); }
        finally { busy = false; }
    }

    private async void ShopClicked(object? sender, EventArgs e)
    {
        if (busy || match is not { } selected || !IsTop)
            return;
        busy = true;
        Amount.Unfocus();
        try
        {
            if (viewList)
            {
                await ShowListAsync();
                return;
            }
            var preview = await Task.Run(() => diary.PreviewRecipeGroceries(week, selected));
            if (!IsTop || match != selected)
                return;
            string review = preview.ReviewCount > 0 ? $"\nCheck separately · {preview.ReviewCount}" : "";
            if (preview.Additions.Length == 0)
            {
                ShowResult(preview.ReviewCount > 0 ? "Review units and dates before adding more." : "Already in To buy.");
                return;
            }
            var lines = preview.Additions.Select(item => $"• {item}").ToList();
            if (preview.AlreadyListed > 0)
                lines.Add($"Already in To buy · {preview.AlreadyListed}");
            string message = $"{week.DateRange}\n{recipe.Name} · {selected.Portions}\n\n{string.Join("\n", lines)}{review}" +
                "\n\nOnly quantities still missing after pantry stock and To buy are added.";
            if (!await DisplayAlertAsync("Add to shopping list?", message, "Add to list", "Cancel") || !IsTop || match != selected)
                return;
            var stockDate = PantryRecipeIndex.StockDate(DailyNavigation.Today, destination == EntryDestination.Draft ? day : null);
            bool added = await Task.Run(() => diary.TryAddRecipeGroceries(week, selected, preview, stockDate));
            if (!IsTop)
                return;
            if (!added)
            {
                await ReloadAsync();
                await DisplayAlertAsync("Quantities changed", "Check the updated ingredients and shopping list before trying again.", "OK");
                return;
            }
            int count = preview.Additions.Length;
            ShowResult(count == 1 ? "Added 1 item." : $"Added {count} items.");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsTop)
                await DisplayAlertAsync("Couldn’t update the list", "Review your shopping list before trying again.", "OK");
        }
        finally { busy = false; }
    }

    private void ShowResult(string result)
    {
        viewList = true;
        Shop.Text = "View list";
        Message.Text = $"{result}  {week.DateRange}";
        SemanticScreenReader.Default.Announce(Message.Text);
    }

    private async Task ShowListAsync()
    {
        var stack = Navigation.NavigationStack.ToArray();
        int index = Array.FindLastIndex(stack, page => page is ShoppingListPage);
        if (index < 0)
        {
            await Navigation.PushAsync(new ShoppingListPage(diary, catalog, day));
            return;
        }
        ((ShoppingListPage)stack[index]).SelectState(ShoppingState.ToBuy);
        for (int i = stack.Length - 2; i > index; i--)
            Navigation.RemovePage(stack[i]);
        await Navigation.PopAsync();
    }
}
