using Microsoft.Data.Sqlite;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace CalorieContext.Mobile;

internal sealed record ShoppingRow(ShoppingItem Item, bool Stocked, ShoppingQuantity? OnHand)
{
    public bool CanStock => Item.IsDone && !Stocked;
    public string StockDescription => $"Stock {Item.Name} in pantry";
    public string Detail => Item.IsDone && Stocked ? $"{Item.Detail} · Stocked"
        : OnHand is null ? Item.Detail : $"{Item.Detail} · On hand {OnHand.Display}";
}

internal sealed class ShoppingRows(ShoppingGroup group, MealPlanWeek week, PantryInventory pantry)
    : List<ShoppingRow>(group.Select(item => new ShoppingRow(item, pantry.Stocked(week, item), pantry.OnHand(item))))
{
    public string Title => group.Title;
}

public partial class ShoppingListPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly day;
    private readonly MealPlanWeek week;
    private readonly List<ShoppingItem> items = [];
    private PantryInventory pantry = new([]);
    private ShoppingState filter;
    private bool busy;
    private bool noDrafts;
    private (int Index, ShoppingItem Before)? lastChange;

    internal void SelectState(ShoppingState state) => filter = state;

    internal ShoppingListPage(DiaryStore diary, FoodCatalog catalog, DateOnly day)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.day = day;
        week = MealPlanWeek.Containing(day);
        InitializeComponent();
        Range.Text = week.First.Year != week.Last.Year ? week.DateRange
            : week.First.Month == week.Last.Month ? $"{week.First:MMM d} – {week.Last:d, yyyy}"
            : week.DateRange;
        SemanticProperties.SetDescription(Range, week.DateRange);
        ToolbarItems.Remove(ShareAction);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!busy)
            await LoadAsync();
    }

    private async Task LoadAsync(bool refresh = false)
    {
        busy = true;
        lastChange = null;
        UndoPanel.IsVisible = false;
        try
        {
            var (list, inventory) = await Task.Run(() =>
                (diary.ReadShoppingList(week, refresh), new PantryInventory(diary.ReadPantry())));
            pantry = inventory;
            items.Clear();
            items.AddRange(list.Items);
            noDrafts = list.PlannedItemCount == 0;
            UpdateButton.IsVisible = list.PlanChanged;
            AddButton.IsEnabled = true;
            if (items.Count == 0 || refresh)
                filter = ShoppingState.ToBuy;
            ShowItems();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.IsVisible = true;
            Status.Text = "Couldn’t load the shopping list. Reopen it from the meal planner to retry.";
        }
        finally { busy = false; }
    }

    private void ShowItems()
    {
        bool any = items.Count > 0;
        if (any && !ToolbarItems.Contains(ShareAction))
            ToolbarItems.Add(ShareAction);
        if (!any)
            ToolbarItems.Remove(ShareAction);
        Summary.IsVisible = Filters.IsVisible = Tools.IsVisible = any;
        BudgetButton.IsVisible = ExportButton.IsVisible = filter == ShoppingState.ToBuy && items.Any(i => !i.IsDone);
        int purchased = items.Count(item => item.IsChecked);
        int have = items.Count(item => item.State == ShoppingState.Have);
        int needed = items.Count - have;
        Tally.Text = needed == 0 ? "Nothing to buy" : $"{purchased:N0} of {needed:N0} purchased";
        AtHome.Text = $"{have:N0} at home";
        Progress.Progress = needed == 0 ? 1 : (double)purchased / needed;
        FilterButtons.Select(ToBuy, filter == ShoppingState.ToBuy);
        FilterButtons.Select(Purchased, filter == ShoppingState.Purchased);
        FilterButtons.Select(Have, filter == ShoppingState.Have);
        var groups = ShoppingList.Groups(items.Where(item => ShoppingList.Matches(item, Query.Text)), filter);
        var candidates = groups.SelectMany(group => group)
            .Where(i => i.IsChecked && i.Quantity is { IsValid: true } && !pantry.Stocked(week, i)).ToArray();
        StockPurchases.IsVisible = candidates.Length > 0;
        StockPurchases.Text = $"Stock pantry · {candidates.Length}";
        StockPurchases.CommandParameter = candidates;
        Groceries.ItemsSource = groups.Select(group => new ShoppingRows(group, week, pantry)).ToArray();
        var messages = new List<string>();
        if (UpdateButton.IsVisible)
            messages.Add(noDrafts ? "No groceries needed from drafts. Your list is still saved." : "Your meal plan has changed.");
        if (!any)
            messages.Add("Add an item here or plan a food or recipe for this week.");
        else if (groups.Length == 0 && !string.IsNullOrWhiteSpace(Query.Text))
            messages.Add("No matching items in this tab.");
        else if (groups.Length == 0)
            messages.Add(filter switch
            {
                ShoppingState.ToBuy => "All set for this week. Nothing left to buy.",
                ShoppingState.Have => "Choose Edit on an item to mark it as already at home.",
                _ => "Tap a row in To buy to mark it as purchased."
            });
        else if (filter == ShoppingState.Have)
            messages.Add("Tap an item to move it back to To buy.");
        Status.Text = string.Join(" ", messages);
        Status.IsVisible = messages.Count > 0;
    }

    private void FilterClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        filter = sender == ToBuy ? ShoppingState.ToBuy : sender == Have ? ShoppingState.Have : ShoppingState.Purchased;
        ShowItems();
    }

    private async void ToggleClicked(object? sender, EventArgs e)
    {
        if (busy || sender is not Button { CommandParameter: ShoppingItem item })
            return;
        int index = items.IndexOf(item);
        if (index < 0)
            return;
        busy = true;
        try
        {
            if (await Task.Run(() => diary.TryToggleShoppingItem(week, index, item)))
            {
                items[index] = item.Toggled;
                lastChange = (index, item);
                UndoMessage.Text = $"{(item.Toggled.IsChecked ? "Purchased" : "To buy")} · {item.Name}";
                SemanticProperties.SetDescription(UndoButton, $"Undo change to {item.Name}");
                UndoPanel.IsVisible = true;
                ShowItems();
                SemanticScreenReader.Default.Announce(UndoMessage.Text + ". Undo available.");
            }
            else
                await LoadAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t save item", "Tap the item again to retry.", "OK");
        }
        finally { busy = false; }
    }

    private async void UndoClicked(object? sender, EventArgs e)
    {
        if (busy || lastChange is not { } change) return;
        busy = true;
        try
        {
            // A Have item must go back to Have. Toggling a second time would mark it purchased.
            var (index, before) = change;
            if (!await Task.Run(() => diary.TrySaveShoppingItem(week, index, before.Toggled, before)))
            {
                await LoadAsync();
                await DisplayAlertAsync("List changed", "The list was refreshed. Your more recent change was kept.", "OK");
                return;
            }
            items[index] = before;
            lastChange = null;
            UndoPanel.IsVisible = false;
            filter = before.State;
            Query.Text = "";
            ShowItems();
            SemanticScreenReader.Default.Announce($"Restored {before.Name}.");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t undo", "Check the list and try again.", "OK");
        }
        finally { busy = false; }
    }

    private async void AddClicked(object? sender, EventArgs e) => await OpenEditorAsync(null);

    private async void ReviewStockClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        busy = true;
        try
        {
            var stock = await Task.Run(diary.ReadPantry);
            var review = new GroceryReview(week, DailyNavigation.Today, stock, items.ToArray());
            filter = ShoppingState.ToBuy;
            Query.Text = "";
            await Navigation.PushAsync(new GroceryReviewPage(diary, review));
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            await DisplayAlertAsync("Pantry review", "Couldn’t load stock. Try again.", "OK");
        }
        finally { busy = false; }
    }

    private async void PantryClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            if (Navigation.NavigationStack.Reverse().Skip(1).FirstOrDefault() is PantryPage)
                await Navigation.PopAsync();
            else
                await Navigation.PushAsync(new PantryPage(diary, catalog, day));
        }
        finally { busy = false; }
    }

    private async void StockClicked(object? sender, EventArgs e)
    {
        if (busy || sender is not Button { CommandParameter: ShoppingItem item } || !item.IsDone)
            return;
        busy = true;
        try { await Navigation.PushAsync(new PantryItemPage(diary, week, source: item)); }
        finally { busy = false; }
    }

    private async void StockPurchasesClicked(object? sender, EventArgs e)
    {
        if (busy || StockPurchases.CommandParameter is not ShoppingItem[] { Length: > 0 } selection) return;
        busy = true;
        try { await Navigation.PushAsync(new StockPurchasesPage(diary, week, selection)); }
        finally { busy = false; }
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: ShoppingItem item })
            await OpenEditorAsync(item);
    }

    private async Task OpenEditorAsync(ShoppingItem? item)
    {
        if (busy || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            return;
        busy = true;
        try
        {
            await Navigation.PushAsync(new ShoppingItemPage(diary, week, item is null ? -1 : items.IndexOf(item),
                item, state => filter = state));
        }
        finally { busy = false; }
    }

    private async void UpdateClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            if (await DisplayAlertAsync("Update from plan?",
                "Use the remaining drafts and current recipes. Extra items and edited quantities stay on your list. Other items removed from the plan will disappear. Larger planned amounts reopen purchases.",
                "Update", "Cancel"))
                await LoadAsync(refresh: true);
        }
        finally { busy = false; }
    }

    private void SearchChanged(object? sender, TextChangedEventArgs e) => ShowItems();

    private async void ChangesClicked(object? sender, EventArgs e)
    {
        if (busy || Platform.CurrentActivity is not MainActivity activity) return;
        busy = true;
        try
        {
            var choice = await DisplayActionSheetAsync("Windows groceries", "Cancel", null,
                "Export from Prices & packs", "Review Windows changes");
            if (choice == "Export from Prices & packs")
            {
                if (!items.Any(i => !i.IsDone))
                    await DisplayAlertAsync("Nothing to export", "Only items still to buy are included.", "OK");
                else await OpenBudgetAsync();
                return;
            }
            if (choice != "Review Windows changes") return;
            using var picked = await activity.PickDocumentAsync();
            if (picked == null) return;
            var preview = await Task.Run(() =>
            {
                using var input = AndroidFileDocument.OpenRead(picked);
                var buffer = new byte[Core.GrocerySheet.ByteLimit + 1];
                int count = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                return diary.PreviewChanges(week, Core.GroceryChanges.Decode(buffer.AsSpan(0, count)));
            });
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PushAsync(new GroceryReplyPage(diary, preview));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or SqliteException or
            UnauthorizedAccessException or Java.Lang.RuntimeException or InvalidOperationException)
        {
            await DisplayAlertAsync("Windows groceries", ex is InvalidDataException ? ex.Message :
                "Couldn’t read that file. Choose the .ccchanges.json file saved on Windows.", "OK");
        }
        finally { busy = false; }
    }

    private async void BudgetClicked(object? sender, EventArgs e)
    {
        if (busy || !items.Any(i => !i.IsDone)) return;
        await OpenBudgetAsync();
    }

    private async Task OpenBudgetAsync()
    {
        busy = true;
        try
        {
            var snapshot = items.ToArray();
            var estimate = await Task.Run(() => diary.ShoppingEstimate(week, snapshot));
            await Navigation.PushAsync(new GroceryBudgetPage(diary, week, snapshot, estimate));
        }
        catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            await DisplayAlertAsync("Estimate unavailable", "Review the list and try again.", "Close");
        }
        finally { busy = false; }
    }

    private async void ExportClicked(object? sender, EventArgs e)
    {
        if (busy || !items.Any(i => !i.IsDone)) return;
        busy = true;
        try { await Navigation.PushAsync(new GroceryExportPage(items, Query.Text)); }
        finally { busy = false; }
    }

    private async void ShareClicked(object? sender, EventArgs e)
    {
        if (busy || items.Count == 0)
            return;
        busy = true;
        try
        {
            const string copy = "Copy to buy", remaining = "Share to buy only", everything = "Full list with statuses";
            string? choice = await DisplayActionSheetAsync("Shopping list · all aisles", "Cancel", null,
                items.Any(item => !item.IsDone) ? [copy, remaining, everything] : [everything]);
            if (choice == copy)
            {
                await Clipboard.Default.SetTextAsync(ShoppingList.ToBuyText(items));
                await DisplayAlertAsync("To buy copied", "Paste the remaining items into your grocery app. Each item is on its own line.", "OK");
                return;
            }
            if (choice is not (remaining or everything)) return;
            bool full = choice == everything;
            await Share.Default.RequestAsync(new ShareTextRequest
            {
                Title = "Share shopping list",
                Text = ShoppingList.ShareText(week, items, full)
            });
        }
        catch (Exception error) when (error is FeatureNotSupportedException or InvalidOperationException or ArgumentException)
        {
            await DisplayAlertAsync("Couldn’t share list", "Choose an app that accepts plain text and try again.", "OK");
        }
        finally { busy = false; }
    }
}
