using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed partial class MealPlannerWindow : Window
{
    private static readonly IReadOnlyList<string> Meals = DiaryMeals.InDayOrder;
    private readonly Store store;
    private readonly FoodSearch search;
    private readonly HealthProfile healthProfile;
    private readonly Func<string, Food, IReadOnlyList<DiaryEntry>, FoodHealthContext> healthForDay;
    private readonly Func<Food, RecallService?> recallsFor;
    private readonly DailyTargetTile[] targetTiles;
    private CancellationTokenSource? searchRequest;
    private IReadOnlyList<DiaryEntry> draft = [];
    private string? dateKey;
    private bool loaded;

    public DateTime? LoggedDate { get; private set; }
    public int LoggedCount { get; private set; }

    internal MealPlannerWindow(Window owner, Store store, FoodSearch search, DateTime date, HealthProfile healthProfile,
        Func<string, Food, IReadOnlyList<DiaryEntry>, FoodHealthContext> healthForDay, Func<Food, RecallService?> recallsFor)
    {
        this.store = store;
        this.search = search;
        this.healthProfile = healthProfile;
        this.healthForDay = healthForDay;
        this.recallsFor = recallsFor;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        PlanDate.SelectedDate = date.Date;
        targetTiles = DailyTargetDefinition.Food.Select(goal => new DailyTargetTile(goal.Label, goal.Unit)).ToArray();
        foreach (var tile in targetTiles) ProjectedTargets.Children.Add(tile);
    }

    private void Groceries_Click(object sender, RoutedEventArgs e)
    {
        try { new GroceryWindow(this, store, DateOnly.FromDateTime(PlanDate.SelectedDate ?? DateTime.Today)).ShowDialog(); }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            MessageBox.Show(this, "Could not read the shopping estimate. Check saved drafts.", Title);
        }
    }

    private void Planner_Loaded(object sender, RoutedEventArgs e)
    {
        if (loaded) return;
        loaded = true;
        Run(() =>
        {
            var meals = store.SavedMeals();
            SavedMeals.ItemsSource = meals;
            EmptySavedMeals.Visibility = meals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ReloadDraft();
        });
        FoodSearchBox.Focus();
    }

    private void PlanDate_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!loaded) return;
        Run(() =>
        {
            SetStatus("");
            ReloadDraft();
        });
    }

    private void PlanDate_Invalid(object? sender, DatePickerDateValidationErrorEventArgs e) =>
        SetStatus("Enter a valid date or choose it on the calendar.", error: true);

    private void DraftDates_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (DraftDates.SelectedItem is DateTime date && PlanDate.SelectedDate != date)
            PlanDate.SelectedDate = date;
    }

    private void ReloadDraft(long? selectEntry = null)
    {
        dateKey = null;
        draft = [];
        DraftGrid.ItemsSource = null;
        EmptyDraft.Text = "Choose a plan date to see its draft.";
        EmptyDraft.Visibility = Visibility.Visible;
        ProjectionSummary.Text = "Choose a date to preview its totals.";
        ProjectedTargets.Visibility = Visibility.Collapsed;
        UpdateActions();

        var selectedDate = PlanDate.SelectedDate;
        var dates = store.MealPlanDates();
        // Reuse the collection during a date selection so the selector can finish its event.
        if (DraftDates.ItemsSource is not IEnumerable<DateTime> displayedDates || !displayedDates.SequenceEqual(dates))
            DraftDates.ItemsSource = dates;
        DraftDates.SelectedIndex = dates.FindIndex(candidate => candidate == selectedDate);
        if (selectedDate is not DateTime date) return;

        string key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        draft = store.PlannedEntries(key);
        ShowProjection(key, store.Entries(key));
        dateKey = key;
        DraftGrid.ItemsSource = draft;
        if (selectEntry is long id) DraftGrid.SelectedItem = draft.FirstOrDefault(entry => entry.Id == id);
        EmptyDraft.Text = "Drag foods or saved meals here, or use the Add buttons.";
        EmptyDraft.Visibility = draft.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateActions();
    }

    private void ShowProjection(string key, IReadOnlyList<DiaryEntry> logged)
    {
        DiaryEntry[] combined = [.. logged, .. draft];
        var nutrition = Nutrients.Sum(combined.Select(entry => entry.Nutrition));
        var fibre = DiaryFibreTotal.From(combined);
        double?[] amounts = [nutrition.Calories, nutrition.Carbs, nutrition.Fat, nutrition.Protein, fibre.Grams];
        double active = store.Exercises(key).Sum(exercise => exercise.ActiveCredit);
        double credit = EnergyBalance.Adjustment(store.Goal("exercise_credit_percent"));
        var calendar = store.TargetsFor(key);
        for (int i = 0; i < targetTiles.Length; i++)
        {
            var goal = DailyTargetDefinition.Food[i];
            var target = calendar.Goal(goal.Key, store.Goal);
            if (i == 0) target = EnergyBalance.Budget(target, active, credit);
            var coverage = goal.Key == "fiber_target" ? fibre.CoverageNote : null;
            targetTiles[i].Show(DailyTargetReading.Create(amounts[i], target, goal.Minimum, coverage));
        }
        ProjectionSummary.Text = $"{FoodCount(draft.Count)} in the draft · {FoodCount(logged.Count)} already logged";
        ProjectedTargets.Visibility = Visibility.Visible;
    }

    private void Library_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loaded) UpdateActions();
    }

    private void DraftGrid_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loaded) UpdateActions();
    }

    private void UpdateActions()
    {
        bool hasDate = dateKey is not null;
        bool selected = hasDate && DraftGrid.SelectedItem is DiaryEntry;
        EditDraft.IsEnabled = RemoveDraft.IsEnabled = selected;
        AddFood.IsEnabled = hasDate && FoodResults.SelectedItem is Food;
        AddSavedMeal.IsEnabled = hasDate && SavedMeals.SelectedItem is SavedMeal;
        LogDraft.IsEnabled = hasDate && draft.Count > 0;
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchFoodsAsync();

    private void FindFood_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        Sources.SelectedItem = FoodsTab;
        FoodSearchBox.Focus();
        FoodSearchBox.SelectAll();
        e.Handled = true;
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SearchFoodsAsync();
        }
        else if (e.Key == Key.Down && FoodResults.Items.Count > 0)
        {
            FoodResults.SelectedIndex = 0;
            FoodResults.ScrollIntoView(FoodResults.SelectedItem);
            FoodResults.UpdateLayout();
            if (FoodResults.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first)
                e.Handled = first.Focus();
        }
    }

    private async Task SearchFoodsAsync()
    {
        searchRequest?.Cancel();
        searchRequest = null;
        FoodResults.ItemsSource = null;
        string query = FoodSearchBox.Text.Trim();
        bool favorites = OnlyFavorites.IsChecked == true;
        if (query.Length == 0 && !favorites)
        {
            SearchStatus.Text = "Search by food name or barcode.";
            return;
        }

        using var request = new CancellationTokenSource();
        searchRequest = request;
        SearchStatus.Text = "Searching foods…";
        var progress = new Progress<string>(message =>
        {
            if (ReferenceEquals(searchRequest, request))
                SearchStatus.Text = message.StartsWith("Basic search:", StringComparison.Ordinal) ? "Searching without the index…" : message;
        });
        try
        {
            var foods = await search.SearchAsync(query, "All", favorites, "Relevance", ((IProgress<string>)progress).Report, request.Token);
            if (!ReferenceEquals(searchRequest, request)) return;
            FoodResults.ItemsSource = foods;
            FoodResults.SelectedIndex = foods.Count == 0 ? -1 : 0;
            SearchStatus.Text = foods.Count == 0 ? "No foods found." : $"{FoodCount(foods.Count)} found" + (foods.Count == 500 ? " (first 500)." : ".");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            if (ReferenceEquals(searchRequest, request)) SearchStatus.Text = "Food search could not finish. " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(searchRequest, request)) searchRequest = null;
        }
    }

    private void AddFood_Click(object sender, RoutedEventArgs e)
    {
        if (FoodResults.SelectedItem is Food food)
            AddFoodToDraft(food, (DraftGrid.SelectedItem as DiaryEntry)?.Meal);
    }

    private void AddFoodToDraft(Food food, string? destination)
    {
        if (dateKey is not string key) return;
        Run(() =>
        {
            var servings = store.Servings(food);
            if (servings.Count == 0) throw new InvalidOperationException("This food has no available serving size.");
            string meal = destination ?? Meals[0];
            var choices = Meals.Contains(meal) ? Meals : [.. Meals, meal];
            var dialog = new FoodDropDialog(this, food, meal, servings, null, 1, healthForDay(key, food, draft),
                choices, recallsFor(food), planning: true);
            if (dialog.ShowDialog() != true) return;

            store.AddPlannedFood(key, dialog.SelectedMeal, food, dialog.SelectedServing, dialog.Quantity, dialog.ReferenceNutrition);
            ReloadDraft();
            SetStatus($"Added {food.Name} to the draft.");
        });
    }

    private void AddSavedMeal_Click(object sender, RoutedEventArgs e)
    {
        if (SavedMeals.SelectedItem is SavedMeal meal)
            AddSavedMealToDraft(meal, null);
    }

    private void AddSavedMealToDraft(SavedMeal meal, string? destination)
    {
        if (dateKey is not string key || PlanDate.SelectedDate is not DateTime date) return;
        Run(() =>
        {
            string initialMeal = destination ?? meal.SourceMeal;
            var choices = Meals.Contains(initialMeal) ? Meals : [.. Meals, initialMeal];
            var dialog = new SavedMealAddDialog(this, meal.Name, date, choices, initialMeal, planning: true);
            if (dialog.ShowDialog() != true) return;

            int count = store.AddPlannedMeal(meal.Id, key, dialog.Destination, dialog.Portions);
            ReloadDraft();
            SetStatus($"Added {meal.Name} to the draft ({FoodCount(count)}).");
        });
    }

    private void EditDraft_Click(object sender, RoutedEventArgs e)
    {
        if (DraftGrid.SelectedItem is not DiaryEntry row) return;
        Run(() =>
        {
            var food = store.ResolveDiaryFood(row);
            var edit = DiaryServingEdit.Create(row, food, food is null ? [] : store.Servings(food));
            var dialog = new DiaryFoodEditDialog(this, edit, Meals, healthProfile, planning: true);
            if (dialog.ShowDialog() != true) return;

            UpdateDraft(() => store.ChangePlannedFood(edit, dialog.Meal, dialog.SelectedServing, dialog.Quantity), row.Id);
            SetStatus($"Updated {row.Name} in the draft.");
        });
    }

    private void RemoveDraft_Click(object sender, RoutedEventArgs e)
    {
        if (DraftGrid.SelectedItem is not DiaryEntry row) return;
        Run(() =>
        {
            UpdateDraft(() => store.RemovePlannedFood(row));
            SetStatus($"Removed {row.Name} from the draft.");
            DraftGrid.Focus();
        });
    }

    private void DraftRow_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is DataGridRow { Item: DiaryEntry row }) DraftGrid.SelectedItem = row;
        else e.Handled = true;
    }

    private void LogDraft_Click(object sender, RoutedEventArgs e)
    {
        if (dateKey is not string key || PlanDate.SelectedDate is not DateTime date || draft.Count == 0) return;
        Run(() =>
        {
            if (MessageBox.Show(this,
                $"Move {FoodCount(draft.Count)} from the draft into the diary for {date:D}? This adds them alongside foods already logged for that date.",
                "Add plan to diary", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            try { LoggedCount = store.LogMealPlan(key, draft); }
            catch (InvalidOperationException)
            {
                ReloadDraft();
                throw;
            }
            LoggedDate = date;
            DialogResult = true;
        });
    }

    private void UpdateDraft(Action update, long? selectEntry = null)
    {
        try { update(); }
        catch (InvalidOperationException)
        {
            ReloadDraft();
            throw;
        }
        ReloadDraft(selectEntry);
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or SqliteException or IOException or UnauthorizedAccessException)
        {
            SetStatus(ex.Message, error: true);
        }
    }

    private void SetStatus(string description, bool error = false)
    {
        PlanStatus.SetResourceReference(ForegroundProperty, error ? "DangerText" : "MutedText");
        PlanStatus.Text = description;
    }

    private static string FoodCount(int count) => $"{count:N0} {(count == 1 ? "food" : "foods")}";

    protected override void OnClosed(EventArgs e)
    {
        searchRequest?.Cancel();
        searchRequest = null;
        base.OnClosed(e);
    }
}
