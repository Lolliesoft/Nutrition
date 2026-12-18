using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MealHistoryPage : ContentPage
{
    private readonly DiaryStore store;
    private readonly DateOnly target;
    private readonly string? meal;
    private readonly Action<ScanReview, QuickLogReceipt> logged;
    private sealed class MealItem(CheckBox check, DiaryEntry original)
    {
        internal CheckBox Check => check;
        internal DiaryEntry Original => original;
        internal RecipeIngredient Portion { get; set; } = ScanPortion.Ingredient(original);
    }
    private readonly List<MealItem> selection = [];
    private IReadOnlyList<DiaryNutrient> tracked = [];
    private readonly PastMeal? initial;
    private int offset, version;
    private bool ready, busy, frequent, started;

    internal MealHistoryPage(DiaryStore store, DateOnly target, string? meal, Action<ScanReview, QuickLogReceipt> logged,
        PastMeal? initial = null, bool frequent = false, bool fromDashboard = false)
    {
        InitializeComponent();
        this.store = store;
        this.target = target;
        this.meal = meal;
        this.logged = logged;
        this.initial = initial;
        this.frequent = frequent;
        Category.ItemsSource = new[] { "All meals" }.Concat(DiaryEntry.Meals).ToArray();
        Category.SelectedIndex = fromDashboard && meal != null && DiaryEntry.Meals.Contains(meal)
            ? Array.IndexOf(DiaryEntry.Meals.ToArray(), meal) + 1 : 0;
        if (fromDashboard && target.DayNumber > 0) Through.Date = target.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        TargetDate.Text = $"To {target:MMM d, yyyy}";
        UpdateMode();
        ready = true;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!started && initial != null)
        {
            started = true;
            await ChooseAsync(initial);
        }
        else if (History.IsVisible) await LoadAsync();
    }

    private void UpdateMode()
    {
        Pager.IsVisible = !frequent;
        Explanation.Text = frequent ? "Same foods logged at least twice in 90 days ending" : "Browse meals on or before";
        Meals.EmptyView = frequent ? "No repeated meals in this period. Try Recent." : "No meals for these dates.";
        foreach (var button in new[] { Recent, Frequent })
        {
            bool active = (button == Frequent) == frequent;
            button.SetDynamicResource(BackgroundColorProperty, active ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, active ? $"{button.Text}, selected" : button.Text);
        }
    }

    private async void ModeClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        frequent = sender == Frequent;
        offset = 0;
        UpdateMode();
        await LoadAsync();
    }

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
            bool ranked = frequent;
            var list = await Task.Run(() => ranked ? store.FrequentMeals(through, category) : store.PastMeals(through, category, skip));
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
        await ChooseAsync(past);
    }

    private async Task ChooseAsync(PastMeal past)
    {
        busy = true;
        History.IsEnabled = false;
        try
        {
            var items = await Task.Run(() => store.ReadDay(past.Day).Where(x => x.Meal == past.Meal).ToArray());
            tracked = await Task.Run(store.ReadDiaryNutrients);
            if (items.Length == 0) { await LoadAsync(); return; }
            selection.Clear();
            Foods.Clear();
            foreach (var item in items)
            {
                var check = new CheckBox { IsChecked = true, MinimumHeightRequest = 48 };
                SemanticProperties.SetDescription(check, $"Include {item.Name}");
                var selected = new MealItem(check, item);
                var label = new Label { Text = item.Name, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
                label.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => check.IsChecked = !check.IsChecked) });
                var portion = new Button { MinimumHeightRequest = 44, FontSize = 14, Padding = new Thickness(10, 4),
                    HorizontalOptions = LayoutOptions.Start };
                portion.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
                portion.SetDynamicResource(Button.TextColorProperty, "Accent");
                void UpdatePortion()
                {
                    portion.Text = $"{selected.Portion.Portion} · {selected.Portion.Energy}  ▾";
                    SemanticProperties.SetDescription(portion, $"Change {item.Name} portion, {portion.Text}");
                }
                UpdatePortion();
                portion.Clicked += async (_, _) =>
                {
                    if (busy) return;
                    busy = true;
                    try
                    {
                        var basis = ScanPortion.Ingredient(item);
                        var input = await DisplayPromptAsync(item.Name, basis.UsesGrams ? "Amount in grams" : $"Number of servings · {basis.Serving}",
                            "Update", "Cancel", keyboard: Keyboard.Numeric, initialValue: selected.Portion.Amount.ToString());
                        if (input == null) return;
                        if (!Nutrition.TryParseAmount(input, out var amount) || basis.ForPortion(amount, basis.Unit) is not { } updated)
                        {
                            await DisplayAlertAsync("Check portion", "Enter a positive amount.", "OK");
                            return;
                        }
                        selected.Portion = updated;
                        check.IsChecked = true;
                        UpdatePortion();
                        ShowTotal();
                    }
                    finally { busy = false; }
                };
                var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 8, Padding = new Thickness(0,5) };
                row.Add(check);
                row.Add(new VerticalStackLayout { Children = { label, portion }, Spacing = 4 }, 1);
                Foods.Add(row);
                selection.Add(selected);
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
        finally { busy = false; History.IsEnabled = true; }
    }

    private MealItem[] Selected => selection.Where(pair => pair.Check.IsChecked).ToArray();
    private DiaryEntry[] ToEntries(MealItem[] items, string destination) =>
        items.Select(x => DiaryStore.RepeatFood(x.Original, target, destination, x.Portion.Amount)).ToArray();
    private void ShowTotal()
    {
        var selected = ToEntries(Selected, Destination.SelectedItem as string ?? "");
        Repeat.IsEnabled = selected.Length > 0;
        var value = Nutrition.Total(selected);
        Total.Text = $"{selected.Length} selected · {Nutrition.FormatCalories(value.Calories)}";
        Macros.Text = $"Protein {Nutrition.FormatGrams(value.Protein)} · Carbs {Nutrition.FormatGrams(value.Carbs)} · Fat {Nutrition.FormatGrams(value.Fat)}";
        Tracked.Text = string.Join(" · ", DiaryNutrientTotal.ForFoods(selected, tracked)
            .Select(t => $"{t.Name} {(t.Logged.IsComplete ? t.Amount : "—")}"));
        Tracked.IsVisible = !string.IsNullOrWhiteSpace(Tracked.Text);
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
            var foods = ToEntries(originals, destination);
            var result = await FoodSearchPage.ReviewAndLogAsync(this, store, foods, originals.Select(x => x.Original).ToArray());
            if (result == null) return;
            logged(result.Value.Review, result.Value.Receipt);
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        { await DisplayAlertAsync("Could not repeat meal", "Review the source meal and try again.", "OK"); }
        finally { ChooseFoods.IsEnabled = true; busy = false; }
    }
}
