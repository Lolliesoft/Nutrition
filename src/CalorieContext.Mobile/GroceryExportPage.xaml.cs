using System.ComponentModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace CalorieContext.Mobile;

internal sealed class GroceryChoice(ShoppingItem item, bool selected) : INotifyPropertyChanged
{
    public ShoppingItem Item => item;
    public string Description => $"{item.Category} · {item.Portion}";
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool Selected
    {
        get => selected;
        set
        {
            if (value == selected) return;
            selected = value;
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
        }
    }
}

public partial class GroceryExportPage : ContentPage
{
    private readonly GroceryChoice[] choices;
    private readonly ShoppingCategory[] categories;
    private GroceryChoice[] visible = [];
    private bool busy;

    internal GroceryExportPage(IEnumerable<ShoppingItem> items, string? query)
    {
        InitializeComponent();
        choices = ShoppingList.Groups(items, ShoppingState.ToBuy).SelectMany(g => g)
            .Select(i => new GroceryChoice(i, ShoppingList.Matches(i, query))).ToArray();
        foreach (var choice in choices)
            choice.PropertyChanged += (_, _) => { if (!busy) UpdateCount(); };
        categories = choices.Select(c => c.Item.Category).Distinct().ToArray();
        Aisle.Items.Add("All aisles");
        foreach (var category in categories) Aisle.Items.Add(category.ToString());
        Aisle.SelectedIndex = 0;
    }

    private ShoppingCategory? Scope => Aisle.SelectedIndex > 0 ? categories[Aisle.SelectedIndex - 1] : null;

    private void AisleChanged(object? sender, EventArgs e)
    {
        visible = choices.Where(c => Scope is null || c.Item.Category == Scope).ToArray();
        Rows.ItemsSource = visible;
        UpdateCount();
    }

    private void UpdateCount()
    {
        int count = visible.Count(c => c.Selected);
        CountLabel.Text = $"{count} of {visible.Length} selected";
        AllButton.Text = count == visible.Length ? "Clear selection" : "Select all";
        CopyButton.IsEnabled = PreviewButton.IsEnabled = ShareButton.IsEnabled = count > 0;
        Status.Text = visible.Any(c => c.Selected && c.Item.NeedsReview)
            ? "Items needing review will use names only. Check amounts in your grocery app."
            : "Only selected items in this view will be sent. Your shopping list stays unchanged.";
    }

    private void ItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is GroceryChoice choice) choice.Selected = !choice.Selected;
    }

    private void SelectAllClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        busy = true;
        bool select = visible.Any(c => !c.Selected);
        foreach (var choice in visible) choice.Selected = select;
        busy = false;
        UpdateCount();
    }

    private async void SendClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        var text = ShoppingList.ToBuyText(choices.Where(c => c.Selected).Select(c => c.Item), Amounts.IsToggled, Scope);
        if (text.Length == 0) return;
        busy = true;
        try
        {
            if (sender == PreviewButton)
                await DisplayAlertAsync("To buy", text, "Close");
            else if (sender == CopyButton)
            {
                await Clipboard.Default.SetTextAsync(text);
                Status.Text = "Copied. Paste into your grocery app to add these items.";
            }
            else
                await Share.Default.RequestAsync(new ShareTextRequest { Title = "Groceries to buy", Text = text });
        }
        catch (Exception error) when (error is FeatureNotSupportedException or InvalidOperationException or
            ArgumentException or Java.Lang.Exception)
        {
            Status.Text = "Couldn’t send these items. Try a shorter list or a different app.";
        }
        finally { busy = false; }
    }
}
