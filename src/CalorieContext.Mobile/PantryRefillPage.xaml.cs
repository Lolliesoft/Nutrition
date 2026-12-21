using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class RefillInput(RefillLine line)
{
    internal string Id => line.Item.Id;
    public string Name => line.Item.Name;
    public string Unit => line.Item.Unit;
    public string Detail => line.Detail;
    public string Prompt => $"Buy {Name} in {Unit}";
    public string? State => line.OnList;
    public bool Listed => State is not null;
    public bool Available => !Listed;
    public string? Amount { get; set; }
}

public partial class PantryRefillPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly Action<int> added;
    private KitchenOverview? review;
    private RefillInput[] rows = [];

    internal PantryRefillPage(DiaryStore diary, DateOnly day, Action<int> added)
    {
        this.diary = diary;
        this.day = day;
        this.added = added;
        InitializeComponent();
        Range.Text = MealPlanWeek.Containing(day).DateRange;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (review == null) await LoadAsync();
    }

    private async void ReturnClicked(object? sender, EventArgs args)
    {
        if (!ReturnToPantry.IsEnabled) return;
        ReturnToPantry.IsEnabled = false;
        await Navigation.PopAsync();
    }

    private async Task LoadAsync()
    {
        Message.Text = "Checking low stock…";
        Save.IsVisible = ReturnToPantry.IsVisible = false;
        try
        {
            var fresh = await Task.Run(() => diary.ReadKitchenOverview(day, DailyNavigation.Today));
            var inputs = fresh.Refills().Select(r => new RefillInput(r)).ToArray();
            bool changed = review != null;
            review = fresh;
            rows = inputs;
            Items.ItemsSource = rows;
            Save.IsEnabled = Save.IsVisible = Instructions.IsVisible = rows.Any(r => r.Available);
            ReturnToPantry.IsVisible = !Save.IsVisible;
            Message.Text = rows.Length == 0 ? "No low stock to review."
                : !Save.IsEnabled ? "Every low item already appears on this week’s list."
                : changed ? "Stock or groceries changed. Review the updated list and re-enter amounts."
                : "Stock includes all batches, even those past their dates.";
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Instructions.IsVisible = false;
            ReturnToPantry.IsVisible = true;
            Message.Text = "Couldn’t load this week. Reopen Restock to try again.";
        }
    }

    private async void SaveClicked(object? sender, EventArgs args)
    {
        if (review == null || !Save.IsEnabled) return;
        var purchase = new Dictionary<string, double>();
        foreach (var input in rows.Where(r => r.Available && !string.IsNullOrWhiteSpace(r.Amount)))
        {
            if (!Nutrition.TryParseAmount(input.Amount!, out double quantity) || !new ShoppingQuantity(quantity, input.Unit).IsValid)
            {
                Message.Text = $"Check {input.Name}. Enter a positive amount in {input.Unit}.";
                return;
            }
            purchase.Add(input.Id, quantity);
        }
        if (purchase.Count == 0)
        {
            Message.Text = "Enter at least one amount to add.";
            return;
        }
        Save.IsEnabled = false;
        try
        {
            var summary = string.Join("\n", rows.Where(row => purchase.ContainsKey(row.Id)).Take(5)
                .Select(row => $"{row.Name} · {purchase[row.Id]:G} {row.Unit}"));
            if (purchase.Count > 5) summary += $"\n+ {purchase.Count - 5} more";
            if (!await DisplayAlertAsync("Add to shopping list?",
                $"{review.Week.DateRange}\n\n{summary}\n\nYour pantry quantities will stay the same.", "Add", "Cancel"))
            {
                Save.IsEnabled = true;
                return;
            }
            if (!await Task.Run(() => diary.TryRestock(review, purchase)))
            {
                await LoadAsync();
                return;
            }
            added(purchase.Count);
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Message.Text = "Couldn’t save. Your list has not changed.";
            Save.IsEnabled = true;
        }
    }
}
