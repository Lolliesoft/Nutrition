using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record PantryRow(PantryItem Item, DateOnly Today)
{
    public bool HasBarcode => Item.Barcode != null;
    public string? Barcode => Item.Barcode;
    public string Quantity => Item.Display(Item.Amount);
    public bool InStock => Item.Amount > 0;
    public string? Notice => Item.Notice(Today);
    public bool HasNotice => Notice is not null;
    public bool Flagged => Item.IsLow || Item.IsDated(Today);
    public string UseLabel => $"Use {Item.Name}";
    public string StockLabel => $"Add stock to {Item.Name}";
    public string BuyLabel => $"Add {Item.Name} to shopping list";
    public string EditLabel => $"Edit {Item.Name}";
}

internal sealed class PantryGroup(PantryLocation location, IEnumerable<PantryItem> items, DateOnly today)
    : List<PantryRow>(items.Select(item => new PantryRow(item, today)))
{
    public string Title { get; } = location.ToString();
}

public partial class PantryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly MealPlanWeek week;
    private IReadOnlyList<PantryItem> items = [];
    private PantryFilter filter;
    private PantryCookReceipt? receipt;
    private bool busy;
    private string? feedback;

    internal PantryPage(DiaryStore diary, FoodCatalog catalog, DateOnly day)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        week = MealPlanWeek.Containing(day);
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!busy)
            await LoadAsync();
    }

    private async Task LoadAsync()
    {
        busy = true;
        try
        {
            (items, receipt) = await Task.Run(diary.ReadPantryWithLastCook);
            LastCook.Text = receipt?.UndoBlocked == true ? "Last cook · Portions planned" : "Last cook · View & undo";
            LastCook.IsVisible = receipt is not null;
            ShowItems();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Summary.Text = "Couldn’t load the pantry. Reopen it to retry.";
        }
        finally { busy = false; }
    }

    private void ShowItems()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var query = Query.Text?.Trim() ?? "";
        var barcode = CalorieContext.Core.GlobalTradeItemNumber.Normalize(query) ?? query;
        var visible = items.Where(item => item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || item.Barcode?.Contains(barcode, StringComparison.Ordinal) == true)
            .ToArray();
        int low = visible.Count(item => item.IsLow);
        Restock.IsVisible = items.Any(i => i.IsLow);
        int dated = visible.Count(item => item.IsDated(today));
        SetFilter(AllButton, $"All ({visible.Length})", filter == PantryFilter.All);
        SetFilter(LowButton, $"Low ({low})", filter == PantryFilter.Low);
        SetFilter(DateButton, $"Dates ({dated})", filter == PantryFilter.Dated);
        var groups = visible.Where(item => filter switch
            {
                PantryFilter.Low => item.IsLow,
                PantryFilter.Dated => item.IsDated(today),
                _ => true
            })
            .GroupBy(item => item.Location)
            .Select(group => new PantryGroup(group.Key, group.OrderBy(item => item.BestBefore ?? DateOnly.MaxValue)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase), today)).ToArray();
        Inventory.ItemsSource = groups;
        Empty.IsVisible = groups.Length == 0;
        EmptyMessage.Text = items.Count == 0 ? "Add groceries here or tap Stock on a purchased item in your shopping list."
            : visible.Length == 0 ? "No matching items." : filter == PantryFilter.Low ? "No items are low or out of stock."
            : "No best-before dates to review.";
        Summary.Text = feedback ?? (filter switch
        {
            PantryFilter.Low => "Out of stock or at your low-stock level.",
            PantryFilter.Dated => "Best-before dates within 7 days or already past.",
            _ => $"+ List adds to {week.DateRange}."
        });
    }

    private static void SetFilter(Button button, string text, bool selected)
    {
        button.Text = text;
        button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{text}, selected" : text);
    }

    private void SearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (Inventory is null)
            return;
        feedback = null;
        ShowItems();
    }

    private void FilterClicked(object? sender, EventArgs e)
    {
        Query.Unfocus();
        feedback = null;
        filter = sender == LowButton ? PantryFilter.Low : sender == DateButton ? PantryFilter.Dated : PantryFilter.All;
        ShowItems();
    }

    private async void RestockClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        busy = true;
        Query.Unfocus();
        try
        {
            var shopping = PreviousShoppingList;
            await Navigation.PushAsync(new PantryRefillPage(diary, day, count =>
            {
                feedback = $"Added {count} to the list · {week.DateRange}";
                shopping?.SelectState(ShoppingState.ToBuy);
            }));
        }
        finally { busy = false; }
    }

    private async void LastCookClicked(object? sender, EventArgs e)
    {
        if (busy || receipt is null)
            return;
        busy = true;
        Query.Unfocus();
        try { await Navigation.PushAsync(new CookRecipePage(diary, receipt)); }
        finally { busy = false; }
    }

    private async void ShoppingClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            if (PreviousShoppingList is not null)
                await Navigation.PopAsync();
            else
                await Navigation.PushAsync(new ShoppingListPage(diary, catalog, day));
        }
        finally { busy = false; }
    }

    private ShoppingListPage? PreviousShoppingList => Navigation.NavigationStack.Reverse().Skip(1).FirstOrDefault() as ShoppingListPage;

    private async void ReviewDatesClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        busy = true;
        try { await Navigation.PushAsync(new KitchenPage(diary, catalog, day, dates: true)); }
        finally { busy = false; }
    }

    private async void RecipesClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        busy = true;
        Query.Unfocus();
        try { await Navigation.PushAsync(new PantryRecipesPage(diary, catalog, day)); }
        finally { busy = false; }
    }

    private async void ScanClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        busy = true;
        Query.Text = "";
        feedback = null;
        filter = PantryFilter.All;
        try { await Navigation.PushAsync(new BarcodePage(diary, catalog, day, null, EntryDestination.Diary, pantry: true)); }
        finally { busy = false; }
    }

    private async void AddClicked(object? sender, EventArgs e) => await OpenEditorAsync(null);

    private async void LeftoversClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        busy = true;
        Query.Unfocus();
        try { await Navigation.PushAsync(new LeftoversPage(diary, day)); }
        finally { busy = false; }
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: PantryItem item })
            await OpenEditorAsync(item);
    }

    private async Task OpenEditorAsync(PantryItem? item)
    {
        if (busy)
            return;
        busy = true;
        feedback = null;
        if (item is null)
        {
            filter = PantryFilter.All;
            Query.Text = "";
        }
        try { await Navigation.PushAsync(new PantryItemPage(diary, week, item)); }
        finally { busy = false; }
    }

    private async void UseClicked(object? sender, EventArgs e) => await ChangeAmountAsync(sender, false);
    private async void StockClicked(object? sender, EventArgs e) => await ChangeAmountAsync(sender, true);

    private async Task ChangeAmountAsync(object? sender, bool add)
    {
        if (busy || sender is not Button { CommandParameter: PantryItem item })
            return;
        busy = true;
        try
        {
            string unit = item.Unit == "each" ? "items" : item.Unit;
            // Android can hand the dialog's keyboard to the search box when the prompt closes.
            Query.Unfocus();
            Query.IsEnabled = false;
            string? text;
            try
            {
                text = await DisplayPromptAsync(add ? "Add stock" : "Use from pantry",
                    $"{item.Name} · {item.Display(item.Amount)} on hand\n{(add ? "Amount to add" : "Amount used")} ({unit})",
                    add ? "Add" : "Use", "Cancel", "Amount", maxLength: 20, keyboard: Keyboard.Numeric);
                if (Query.Handler is not null)
                    await Query.HideSoftInputAsync(CancellationToken.None);
            }
            finally { Query.IsEnabled = true; }
            if (text is null)
                return;
            if (!Nutrition.TryParseAmount(text, out var amount) || item.ChangeAmount(amount, add) is not { } updated)
            {
                await DisplayAlertAsync("Check amount", add ? "Enter a positive amount."
                    : "Enter a positive amount up to the quantity on hand.", "OK");
                return;
            }
            bool saved = await Task.Run(() => diary.TrySavePantryItem(item, updated));
            feedback = saved ? $"{item.Name} · {item.Display(updated.Amount)} on hand" : "Item changed. Check the latest quantity.";
            await LoadAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t update the pantry", "Reopen the pantry and try again.", "OK");
        }
        finally { busy = false; }
    }

    private async void BuyClicked(object? sender, EventArgs e)
    {
        if (busy || sender is not Button { CommandParameter: PantryItem item })
            return;
        busy = true;
        try
        {
            var list = await Task.Run(() => diary.ReadShoppingList(week));
            if (list.Items.Any(row => !row.IsDone && string.Equals(row.Name, item.Name, StringComparison.OrdinalIgnoreCase))
                && !await DisplayAlertAsync("Already on the list", $"{item.Name} is already in To buy for {week.DateRange}.",
                    "Add another", "Cancel"))
                return;
            var shopping = PreviousShoppingList;
            await Navigation.PushAsync(new ShoppingItemPage(diary, week, -1, null, state =>
            {
                feedback = $"Added to shopping list · {week.DateRange}";
                shopping?.SelectState(state);
            }, item));
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t open shopping list", "Try again from the meal planner.", "OK");
        }
        finally { busy = false; }
    }
}
