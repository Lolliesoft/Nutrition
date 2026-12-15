using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ShoppingItemPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly MealPlanWeek week;
    private readonly int position;
    private readonly ShoppingItem? original;
    private readonly Action<ShoppingState> select;
    private bool saving;
    private bool reset;

    internal ShoppingItemPage(DiaryStore diary, MealPlanWeek week, int position, ShoppingItem? original,
        Action<ShoppingState> select, PantryItem? refill = null)
    {
        this.diary = diary;
        this.week = week;
        this.position = position;
        this.original = original;
        this.select = select;
        InitializeComponent();
        WeekLabel.Text = week.DateRange;
        bool planned = original is { IsManual: false };
        if (original is not null)
        {
            Title = "Edit item";
            SaveButton.Text = "Save changes";
            DeleteButton.IsVisible = original.IsManual;
            ItemName.MaxLength = Math.Max(ItemName.MaxLength, original.Name.Length);
            ItemName.Text = PlanName.Text = original.Name;
            PlanAmount.Text = $"Meal plan · {original.PlanItem.Portion}";
        }
        NameFields.IsVisible = !planned;
        PlanFields.IsVisible = ResetButton.IsVisible = planned;
        ShowQuantity(original is null ? new ShoppingQuantity(1, "each") : original.Quantity);
        if (refill is not null)
        {
            Title = "Add to shopping list";
            SaveButton.Text = "Add to list";
            ItemName.MaxLength = Math.Max(ItemName.MaxLength, refill.Name.Length);
            ItemName.Text = refill.Name;
            Unit.MaxLength = Math.Max(Unit.MaxLength, refill.Unit.Length);
            Unit.Text = refill.Unit == "each" ? "" : refill.Unit;
            Amount.Text = "";
            Amount.Placeholder = "How much?";
        }
        Category.ItemsSource = new[] { "Automatic" }.Concat(Enum.GetNames<ShoppingCategory>()).ToArray();
        Category.SelectedIndex = original?.CategoryOverride is { } category ? 1 + (int)category : 0;
        Status.ItemsSource = new[] { "To buy", "Purchased", "Already have" };
        Status.SelectedIndex = (int)(original?.State ?? ShoppingState.ToBuy);
        ItemName.TextChanged += (_, _) => UpdateHint();
        Category.SelectedIndexChanged += (_, _) => UpdateHint();
        UpdateHint();
    }

    private void UpdateHint()
    {
        string category = Category.SelectedIndex == 0 && !string.IsNullOrWhiteSpace(ItemName.Text)
            ? $"Suggested category · {ShoppingItem.SuggestCategory(ItemName.Text)}. " : "";
        Hint.Text = category + (original is { IsManual: false }
            ? "Changing this quantity only affects your shopping list." : "Leave the unit blank to count individual items.");
    }

    private void ShowQuantity(ShoppingQuantity? quantity)
    {
        string? number = quantity?.Amount.ToString(CultureInfo.CurrentCulture);
        Amount.MaxLength = Math.Max(Amount.MaxLength, number?.Length ?? 0);
        Unit.MaxLength = Math.Max(Unit.MaxLength, quantity?.Unit.Length ?? 0);
        Amount.Text = number;
        Unit.Text = quantity?.Unit == "each" ? "" : quantity?.Unit;
    }

    private void ResetClicked(object? sender, EventArgs e)
    {
        reset = true;
        ShowQuantity(original?.PlanItem.Quantity);
    }

    private ShoppingItem? ReadItem()
    {
        string name = ItemName.Text?.Trim() ?? "";
        if (name.Length == 0 || name.Any(char.IsControl) || Status.SelectedIndex < 0 || Category.SelectedIndex < 0)
            return null;
        ShoppingQuantity? quantity = null;
        if (!string.IsNullOrWhiteSpace(Amount.Text) || !string.IsNullOrWhiteSpace(Unit.Text))
        {
            if (!ServingMeasurements.TryReadAmount(Amount.Text, original?.Quantity?.Amount, out var value) || value is not double amount)
                return null;
            quantity = new(amount, string.IsNullOrWhiteSpace(Unit.Text) ? "each" : Unit.Text.Trim());
        }
        ShoppingItem result;
        if (original is { IsManual: false })
        {
            if (quantity is null && original.Amount.HasValue)
                return null;
            bool usePlan = quantity == original.PlanItem.Quantity && (reset || original.Adjustment != quantity);
            result = original with { Adjustment = usePlan ? null : quantity };
        }
        else
        {
            if (quantity is null)
                return null;
            result = original is null ? ShoppingItem.Manual(name, quantity)
                : original with { Name = name, Amount = quantity.Amount, Serving = quantity.Unit };
        }
        return result with
        {
            State = (ShoppingState)Status.SelectedIndex,
            CategoryOverride = Category.SelectedIndex == 0 ? null : (ShoppingCategory)(Category.SelectedIndex - 1)
        };
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (ReadItem() is not { IsValid: true } item)
        {
            await DisplayAlertAsync("Check item details", "Enter an item name and a quantity greater than zero.", "OK");
            return;
        }
        await SaveAsync(item);
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (!saving && original is { IsManual: true }
            && await DisplayAlertAsync("Remove item?", $"Remove {original.Name} from this week’s list?", "Remove", "Cancel"))
            await SaveAsync(null);
    }

    private async Task SaveAsync(ShoppingItem? item)
    {
        if (saving)
            return;
        saving = true;
        SaveButton.IsEnabled = DeleteButton.IsEnabled = false;
        try
        {
            bool saved = await Task.Run(() => diary.TrySaveShoppingItem(week, position, original, item));
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                return;
            if (!saved)
                await DisplayAlertAsync("List changed", "Review the updated list before editing this item again.", "OK");
            else if (item is not null)
                select(item.State);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t save item", "Check your device storage and try again.", "OK");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = DeleteButton.IsEnabled = true;
        }
    }
}
