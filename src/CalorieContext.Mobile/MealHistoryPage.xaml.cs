using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MealHistoryPage : ContentPage
{
    private readonly DiaryStore store;
    private readonly DateOnly target;
    private readonly string? meal;
    private readonly Action<ScanReview, QuickLogReceipt> logged;
    private readonly List<(CheckBox Check, DiaryEntry Food)> selection = [];
    private int offset, version;
    private bool ready, busy;

    internal MealHistoryPage(DiaryStore store, DateOnly target, string? meal, Action<ScanReview, QuickLogReceipt> logged)
    {
        InitializeComponent();
        this.store = store;
        this.target = target;
        this.meal = meal;
        this.logged = logged;
        Category.ItemsSource = new[] { "All meals" }.Concat(DiaryEntry.Meals).ToArray();
        Category.SelectedIndex = 0;
        TargetDate.Text = $"To {target:MMM d, yyyy}";
        ready = true;
    }

    protected override async void OnAppearing() { base.OnAppearing(); if (History.IsVisible) await LoadAsync(); }

    private async void PageClicked(object? sender, EventArgs e)
    {
        offset = Math.Max(0, offset + (sender == Older ? 24 : -24));
        await LoadAsync();
    }

    private async void FilterChanged(object? sender, EventArgs e)
    {
        if (!ready) return;
        offset = 0;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        int request = ++version, skip = offset;
        var through = DateOnly.FromDateTime(Through.Date ?? DateTime.Today);
        var category = Category.SelectedIndex > 0 ? Category.SelectedItem as string : null;
        Older.IsEnabled = Newer.IsEnabled = false;
        Meals.ItemsSource = null;
        try
        {
            var list = await Task.Run(() => store.PastMeals(through, category, skip));
            if (request != version) return;
            Meals.ItemsSource = list.Take(24).ToArray();
            Newer.IsEnabled = skip > 0;
            Older.IsEnabled = list.Length > 24;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("History unavailable", "Try another date or reopen the diary.", "OK"); }
    }

    private async void ChooseClicked(object? sender, EventArgs e)
    {
        if (busy || sender is not Button { CommandParameter: PastMeal past }) return;
        busy = true;
        try
        {
            var items = await Task.Run(() => store.ReadDay(past.Day).Where(x => x.Meal == past.Meal).ToArray());
            if (items.Length == 0) { await LoadAsync(); return; }
            selection.Clear();
            Foods.Clear();
            foreach (var item in items)
            {
                var check = new CheckBox { IsChecked = true, MinimumHeightRequest = 48 };
                SemanticProperties.SetDescription(check, $"Include {item.Name}");
                var label = new Label { Text = $"{item.Name}\n{item.PortionDescription ?? "Logged portion"} · {item.Energy}", VerticalOptions = LayoutOptions.Center };
                label.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => check.IsChecked = !check.IsChecked) });
                var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 8 };
                row.Add(check);
                row.Add(label, 1);
                Foods.Add(row);
                selection.Add((check, item));
                check.CheckedChanged += (_, _) => ShowTotal();
            }
            Origin.Text = past.Title;
            Destination.ItemsSource = DiaryEntry.Meals.Append(meal ?? past.Meal).Distinct().ToArray();
            Destination.SelectedItem = meal ?? past.Meal;
            History.IsVisible = false;
            ChooseFoods.IsVisible = true;
            ShowTotal();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not open meal", "Please try again.", "OK"); }
        finally { busy = false; }
    }

    private DiaryEntry[] Selected => selection.Where(pair => pair.Check.IsChecked).Select(pair => pair.Food).ToArray();
    private void ShowTotal()
    {
        var selected = Selected;
        Repeat.IsEnabled = selected.Length > 0;
        Total.Text = $"{selected.Length} selected · {Nutrition.FormatCalories(Nutrition.Total(selected).Calories)}";
    }

    private async void BackClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        ChooseFoods.IsVisible = false;
        History.IsVisible = true;
        await LoadAsync();
    }

    private async void AddClicked(object? sender, EventArgs e)
    {
        if (busy || Destination.SelectedItem is not string destination || Selected is not { Length: > 0 } originals) return;
        busy = true;
        ChooseFoods.IsEnabled = false;
        try
        {
            var foods = originals.Select(entry => DiaryStore.RepeatFood(entry, target, destination)).ToArray();
            var result = await FoodSearchPage.ReviewAndLogAsync(this, store, foods, originals);
            if (result == null) return;
            logged(result.Value.Review, result.Value.Receipt);
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not repeat meal", "Review the source meal and try again.", "OK"); }
        finally { ChooseFoods.IsEnabled = true; busy = false; }
    }
}
