using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed partial class FoodComparisonWindow : Window
{
    private sealed record OrderOption(AlternativeOrder Order, string Label);
    private sealed record FoodMatch(Food Food, string Details)
    {
        public string Name => Food.Name;
        public string AccessibleName => $"{Name}. {Details}";
    }

    private static readonly OrderOption[] Orders =
    [
        new(AlternativeOrder.Name, "Name"),
        new(AlternativeOrder.Calories, "Calories, low to high"),
        new(AlternativeOrder.Sodium, "Sodium, low to high"),
        new(AlternativeOrder.Fibre, "Fibre, high to low")
    ];

    private readonly Store store;
    private readonly WindowsGoalDay? dayGoals;
    private readonly FoodSearch search;
    private readonly Food referenceFood;
    private readonly Nutrients referenceNutrition;
    private Food? alternativeFood;
    private Nutrients? alternativeNutrition;
    private IReadOnlyList<Serving> alternativeServings = [];
    private CancellationTokenSource? lookup;
    private bool loaded;
    private bool choosingPortion;

    internal FoodComparisonWindow(Window owner, Store store, FoodSearch search, Food food, Serving? serving, string quantity, WindowsGoalDay? goals = null)
    {
        this.store = store;
        dayGoals = goals;
        this.search = search;
        referenceFood = food;
        referenceNutrition = store.HealthFacts(food).Nutrition;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;

        SelectedName.Text = food.Name;
        SelectedSource.Text = SourceCaption(food);
        var options = Servings(food);
        SelectedServing.ItemsSource = options;
        SelectedServing.SelectedItem = serving is not null && options.Contains(serving) ? serving : options.FirstOrDefault();
        SelectedQuantity.Text = quantity;
        CategoryOrder.ItemsSource = food.MeasurementUnit is null ? Orders[..1] : Orders;
        CategoryOrder.SelectedIndex = 0;
        CategoryOrder.IsEnabled = SameCategory.IsEnabled = food.Kind != "Custom";
    }

    private async void Comparison_Loaded(object sender, RoutedEventArgs e)
    {
        if (loaded) return;
        loaded = true;
        UpdateComparison();
        SearchBox.Focus();
        if (SameCategory.IsEnabled) await LoadMatchesAsync(category: true);
        else LookupStatus.Text = "Search by name or barcode for alternatives.";
    }

    private void FocusSearch_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
        e.Handled = true;
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await LoadMatchesAsync(category: false);
    private async void SameCategory_Click(object sender, RoutedEventArgs e) => await LoadMatchesAsync(category: true);

    private async void CategoryOrder_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loaded) await LoadMatchesAsync(category: true);
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await LoadMatchesAsync(category: false);
        }
        else if (e.Key == Key.Down && Matches.Items.Count > 0)
        {
            Matches.SelectedIndex = 0;
            Matches.ScrollIntoView(Matches.SelectedItem);
            Matches.UpdateLayout();
            if (Matches.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first)
                e.Handled = first.Focus();
        }
    }

    private async Task LoadMatchesAsync(bool category)
    {
        lookup?.Cancel();
        lookup = null;
        Matches.ItemsSource = null;
        string query = SearchBox.Text.Trim();
        if (!category && query.Length == 0)
        {
            LookupStatus.Text = "Enter a food name or barcode.";
            return;
        }

        using var request = new CancellationTokenSource();
        lookup = request;
        LookupStatus.Text = category ? "Finding foods in the same category…" : "Searching foods…";
        try
        {
            var order = category && CategoryOrder.SelectedItem is OrderOption sort ? sort.Order : AlternativeOrder.Name;
            IReadOnlyList<Food> foods;
            string status;
            if (category)
            {
                var matches = await search.AlternativesAsync(referenceFood, order, request.Token);
                foods = matches.Foods;
                string basis = order == AlternativeOrder.Name ? "" : $" · per 100 {referenceFood.MeasurementUnit}";
                status = matches.Category is string name
                    ? $"{name}{basis} · {ResultCount(foods.Count, matches.HasMore)}"
                    : "Search by name or barcode for alternatives.";
            }
            else
            {
                IProgress<string> progress = new Progress<string>(message =>
                {
                    if (ReferenceEquals(lookup, request))
                        LookupStatus.Text = message.StartsWith("Basic search:", StringComparison.Ordinal) ? "Searching without the index…" : message;
                });
                var found = await search.SearchAsync(query, "All", false, "Relevance", progress.Report, request.Token);
                foods = found.Where(food => (food.Id, food.Kind) != (referenceFood.Id, referenceFood.Kind)).ToArray();
                status = ResultCount(foods.Count, found.Count == 500);
            }
            if (!ReferenceEquals(lookup, request)) return;
            Matches.ItemsSource = foods.Select(food => new FoodMatch(food, MatchCaption(food, order))).ToArray();
            LookupStatus.Text = status;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (ReferenceEquals(lookup, request)) LookupStatus.Text = "Food lookup could not finish. " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(lookup, request)) lookup = null;
        }
    }

    private void Match_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded || Matches.SelectedItem is not FoodMatch match) return;
        if (alternativeFood is { } current && (current.Id, current.Kind) == (match.Food.Id, match.Food.Kind)) return;
        try
        {
            var nutrition = store.HealthFacts(match.Food).Nutrition;
            var options = Servings(match.Food);
            alternativeFood = match.Food;
            alternativeNutrition = nutrition;
            alternativeServings = options;
            AlternativeName.Text = match.Name;
            AlternativeSource.Text = SourceCaption(match.Food);

            choosingPortion = true;
            try
            {
                AlternativeServing.IsEnabled = AlternativeQuantity.IsEnabled = options.Count > 0;
                AlternativeServing.ItemsSource = options;
                AlternativeServing.SelectedIndex = options.Count == 0 ? -1 : 0;
                AlternativeQuantity.Text = "1";
                if (SameMeasurement() && PortionAmount(SelectedServing, SelectedQuantity) is double amount)
                    SetAlternativeAmount(amount);
            }
            finally { choosingPortion = false; }
            UpdateComparison();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            ComparisonStatus.SetResourceReference(ForegroundProperty, "DangerText");
            ComparisonStatus.Text = "The selected alternative could not be read. " + ex.Message;
        }
    }

    private void Portion_Changed(object sender, RoutedEventArgs e)
    {
        if (loaded && !choosingPortion) UpdateComparison();
    }

    private void MatchAmount_Click(object sender, RoutedEventArgs e)
    {
        if (!SameMeasurement() || PortionAmount(SelectedServing, SelectedQuantity) is not double amount) return;
        choosingPortion = true;
        try { SetAlternativeAmount(amount); }
        finally { choosingPortion = false; }
        UpdateComparison();
    }

    private void SetAlternativeAmount(double amount)
    {
        var serving = alternativeServings.FirstOrDefault(item => item.Amount == amount);
        if (serving is null)
        {
            serving = new($"{FormatPortion(amount)} {referenceFood.MeasurementUnit}", amount);
            AlternativeServing.ItemsSource = alternativeServings.Append(serving).ToArray();
        }
        else AlternativeServing.ItemsSource = alternativeServings;
        AlternativeServing.SelectedItem = serving;
        AlternativeQuantity.Text = "1";
    }

    private void UpdateComparison()
    {
        double? selectedAmount = PortionAmount(SelectedServing, SelectedQuantity);
        double? alternativeAmount = PortionAmount(AlternativeServing, AlternativeQuantity);
        var selected = FoodComparison.Portion(referenceFood, referenceNutrition, selectedAmount);
        var alternative = alternativeFood is Food food && alternativeNutrition is Nutrients nutrition
            ? FoodComparison.Portion(food, nutrition, alternativeAmount) : null;
        var rows = FoodComparison.Rows(selected, alternative);
        ComparisonGrid.ItemsSource = dayGoals == null ? rows : dayGoals.Compare(selected, alternative).Concat(rows).ToArray();
        if (dayGoals != null)
            BasisHelp.Text = $"Day totals include either portion on {dayGoals.Date}. Other rows compare the portions alone.";
        SelectedPortion.Text = PortionCaption(referenceFood, SelectedServing, SelectedQuantity, selectedAmount);
        AlternativePortion.Text = PortionCaption(alternativeFood, AlternativeServing, AlternativeQuantity, alternativeAmount);
        MatchAmount.IsEnabled = selected is not null && SameMeasurement() && alternativeServings.Count > 0;
        string? invalid = selected is null ? "Choose a valid serving and quantity for the selected food."
            : alternativeFood is not null && alternative is null ? "Choose a valid serving and quantity for the alternative." : null;
        ComparisonStatus.SetResourceReference(ForegroundProperty, invalid is null ? "MutedText" : "DangerText");
        ComparisonStatus.Text = invalid ?? "— indicates an unavailable amount.";
    }

    private List<Serving> Servings(Food food)
    {
        var options = store.Servings(food).Where(item => double.IsFinite(item.Amount) && item.Amount > 0).ToList();
        if (options.Count == 0 && double.IsFinite(food.Reference) && food.Reference > 0)
            options.Add(new(food.Basis, food.Reference));
        return options;
    }

    private bool SameMeasurement() =>
        referenceFood.MeasurementUnit is string unit && alternativeFood?.MeasurementUnit == unit;

    private static double? PortionAmount(ComboBox serving, TextBox quantity)
    {
        if (serving.SelectedItem is not Serving option ||
            !double.TryParse(quantity.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double count)) return null;
        double amount = count * option.Amount;
        return double.IsFinite(amount) && amount > 0 ? amount : null;
    }

    private static string PortionCaption(Food? food, ComboBox serving, TextBox quantity, double? amount) =>
        amount is not double value ? "" : food?.MeasurementUnit is string unit ? $"{FormatPortion(value)} {unit}"
            : serving.SelectedItem is Serving option ? $"{quantity.Text.Trim()} × {option.Label}" : "";

    private static string FormatPortion(double amount) => amount.ToString(amount < 0.01 ? "G3" : "0.##", CultureInfo.CurrentCulture);

    private static string SourceCaption(Food food) =>
        food.Published is string published ? $"{food.Source} · Published {published}" : food.Source;

    private static string MatchCaption(Food food, AlternativeOrder order)
    {
        var (amount, label) = order switch
        {
            AlternativeOrder.Calories => (food.Nutrition.Calories, "Calories"),
            AlternativeOrder.Sodium => (food.Nutrition.Sodium, "mg sodium"),
            AlternativeOrder.Fibre => (food.Nutrition.Fiber, "g fibre"),
            _ => (null, "")
        };
        string source = SourceCaption(food);
        return amount is double value
            ? $"{source} · {DiaryNutrient.Format(value / food.Reference * 100)} {label} per 100 {food.MeasurementUnit}"
            : source;
    }

    private static string ResultCount(int count, bool more) => count == 0 ? "No matching alternatives" :
        $"{(more ? "First " : "")}{count:N0} {(count == 1 ? "match" : "matches")}";

    protected override void OnClosed(EventArgs e)
    {
        lookup?.Cancel();
        lookup = null;
        base.OnClosed(e);
    }
}
