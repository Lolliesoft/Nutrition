using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class PantryItemPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly MealPlanWeek week;
    private readonly PantryItem? original;
    private readonly ShoppingItem? source;
    private readonly PantryItem initial;
    private bool saving;

    internal PantryItemPage(DiaryStore diary, MealPlanWeek week, PantryItem? original = null, ShoppingItem? source = null,
        string? barcode = null, string? packageName = null)
    {
        this.diary = diary;
        this.week = week;
        this.original = original;
        this.source = source;
        initial = original ?? (source is null
            ? new PantryItem(Guid.NewGuid().ToString("N"), packageName ?? "", 1, "each", PantryLocation.Cupboard, Barcode: barcode)
            : PantryItem.FromShopping(week, source));
        InitializeComponent();
        if (original is not null)
        {
            Title = "Edit pantry item";
            SaveButton.Text = "Save changes";
            RemoveButton.IsVisible = true;
        }
        if (source is not null)
        {
            SourceNote.Text = $"Shopping list · {week.DateRange}. This adds a separate batch to your pantry.";
            SourceNote.IsVisible = true;
        }
        Barcode.Text = initial.Barcode;
        if (barcode != null)
        {
            SourceNote.Text = original == null ? "New batch · Confirm the number of packages or enter the total quantity and unit."
                : "Existing batch · Enter the new total on hand, including the stock already here.";
            SourceNote.IsVisible = true;
        }
        ItemName.MaxLength = Math.Max(ItemName.MaxLength, initial.Name.Length);
        ItemName.Text = initial.Name;
        Unit.MaxLength = Math.Max(Unit.MaxLength, initial.Unit.Length);
        Unit.Text = initial.Unit == "each" ? "" : initial.Unit;
        Unit.TextChanged += (_, _) => UpdateHint();
        UpdateHint();
        ShowNumber(Amount, source is { Quantity: null } ? null : initial.Amount);
        ShowNumber(Minimum, initial.LowAt);
        Place.ItemsSource = Enum.GetNames<PantryLocation>();
        Place.SelectedIndex = (int)initial.Location;
        BestBefore.Date = initial.BestBefore?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        HasDate.IsToggled = initial.BestBefore.HasValue;
    }

    private static void ShowNumber(Entry field, double? amount)
    {
        string? number = amount?.ToString(CultureInfo.CurrentCulture);
        field.MaxLength = Math.Max(field.MaxLength, number?.Length ?? 0);
        field.Text = number;
    }

    private void UpdateHint()
    {
        string unit = string.IsNullOrWhiteSpace(Unit.Text) ? "items" : Unit.Text.Trim();
        MinimumHint.Text = $"Flag this item at or below this amount ({unit}).";
    }

    private void DateToggled(object? sender, ToggledEventArgs e) => BestBefore.IsVisible = e.Value;

    private async void SaveClicked(object? sender, EventArgs e)
    {
        string name = ItemName.Text?.Trim() ?? "";
        string unit = string.IsNullOrWhiteSpace(Unit.Text) ? "each" : Unit.Text.Trim();
        if (name.Length == 0 || name.Any(char.IsControl) || unit.Any(char.IsControl) || Place.SelectedIndex < 0)
        {
            await DisplayAlertAsync("Check item details", "Enter an item name and choose where you store it.", "OK");
            return;
        }
        if (!Nutrition.TryParseOptionalAmount(Amount.Text, initial.Amount, out var value) || value is not double amount
            || !Nutrition.TryParseOptionalAmount(Minimum.Text, initial.LowAt, out var low)
            || (source is not null && amount == 0))
        {
            await DisplayAlertAsync("Check quantities", source is null
                ? "Enter zero or more on hand. The low stock level can be blank or zero or more."
                : "Enter a positive amount to stock. The optional low stock level must be zero or more.", "OK");
            return;
        }
        string? barcode = CalorieContext.Core.GlobalTradeItemNumber.Normalize(Barcode.Text);
        if (!string.IsNullOrWhiteSpace(Barcode.Text) && barcode == null)
        {
            await DisplayAlertAsync("Check barcode", "Use the full UPC, EAN or GTIN, or leave the barcode blank.", "OK");
            return;
        }
        DateOnly? date = HasDate.IsToggled && BestBefore.Date is DateTime chosen ? DateOnly.FromDateTime(chosen) : null;
        await SaveAsync(initial with
        {
            Name = name, Amount = amount, Unit = unit, Location = (PantryLocation)Place.SelectedIndex,
            LowAt = low, BestBefore = date, Barcode = barcode
        });
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (!saving && original is not null &&
            await DisplayAlertAsync("Remove from pantry?", $"Remove this batch of {original.Name}? Your shopping lists will stay intact.",
                "Remove", "Cancel"))
            await SaveAsync(null);
    }

    private async Task SaveAsync(PantryItem? item)
    {
        if (saving)
            return;
        saving = true;
        SaveButton.IsEnabled = RemoveButton.IsEnabled = false;
        try
        {
            bool saved = await Task.Run(() => diary.TrySavePantryItem(original, item, week, source));
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                return;
            if (!saved)
                await DisplayAlertAsync("Item changed", "Reopen the item to see the latest quantities.", "OK");
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or ArgumentException)
        {
            await DisplayAlertAsync("Couldn’t save pantry item", "Check the details and try again.", "OK");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = RemoveButton.IsEnabled = true;
        }
    }
}
