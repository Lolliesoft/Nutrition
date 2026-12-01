using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    const int SavedMealsLibrary = 4;
    const string SavedMealDragFormat = "NutritionDiary.Wpf.SavedMealDrag";

    void RefreshSavedMeals(long? selectId = null)
    {
        selectId ??= (SavedMealsList.SelectedItem as SavedMeal)?.Id;
        var meals = S.SavedMeals();
        SavedMealsList.ItemsSource = meals;
        EmptySavedMeals.Visibility = meals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SavedMealsList.SelectedItem = meals.FirstOrDefault(meal => meal.Id == selectId) ?? meals.FirstOrDefault();
    }

    void SavedMeals_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready) return;
        Run(() =>
        {
            if (SavedMealsList.SelectedItem is not SavedMeal meal)
            {
                SavedMealFoods.ItemsSource = null;
                SavedMealPreview.Visibility = Visibility.Collapsed;
                return;
            }

            var items = S.SavedMealItems(meal.Id);
            SavedMealFoods.ItemsSource = items;
            var total = Nutrients.Sum(items.Select(item => item.Nutrition));
            var foodCount = items.Count == 1 ? "1 food" : $"{items.Count} foods";
            SavedMealSummary.Text = $"{foodCount}  ·  {F(total.Calories)} Calories per portion  ·  {DiaryMeals.DisplayName(meal.SourceMeal)}";
            SavedMealPreview.Visibility = Visibility.Visible;
        });
    }

    void SaveDiaryMeal_Click(object sender, RoutedEventArgs e)
    {
        if (!ready || entries.Count == 0) return;
        var menu = new ContextMenu { PlacementTarget = SaveDiaryMealButton, Placement = PlacementMode.Bottom };
        menu.SetResourceReference(StyleProperty, "FoodActionMenu");
        AddMealSaveItems(menu, entries.Select(entry => entry.Meal).Distinct());
        menu.IsOpen = true;
    }

    void AddMealSaveItems(ContextMenu menu, IEnumerable<string> meals)
    {
        var date = DateKey;
        foreach (var meal in meals)
        {
            var item = new MenuItem { Header = $"Save {DiaryMeals.DisplayName(meal)} as a meal…" };
            item.Click += (_, _) => Run(() => SaveNamedMeal(date, meal));
            menu.Items.Add(item);
        }
    }

    void SaveNamedMeal(string date, string meal)
    {
        var name = PromptForMealName($"Save {DiaryMeals.DisplayName(meal)}", "");
        if (name is null) return;
        var id = S.SaveMeal(date, meal, name);
        DiaryTabs.SelectedIndex = 0;
        SetLibrary(SavedMealsLibrary);
        RefreshSavedMeals(id);
        Status.Text = $"Saved {name}.";
    }

    void RenameSavedMeal_Click(object sender, RoutedEventArgs e)
    {
        if (!ready || SavedMealsList.SelectedItem is not SavedMeal meal) return;
        Run(() =>
        {
            var name = PromptForMealName("Rename saved meal", meal.Name);
            if (name is null) return;
            S.RenameSavedMeal(meal.Id, name);
            RefreshSavedMeals(meal.Id);
            Status.Text = $"Renamed saved meal to {name}.";
        });
    }

    string? PromptForMealName(string title, string name)
    {
        var dialog = new InputDialog(this, title, [("name", "Meal name", name)]);
        dialog.FocusFieldOnLoad("name");
        return dialog.ShowDialog() == true ? dialog.Get("name") : null;
    }

    void DeleteSavedMeal_Click(object sender, RoutedEventArgs e)
    {
        if (!ready || SavedMealsList.SelectedItem is not SavedMeal meal) return;
        Run(() =>
        {
            if (MessageBox.Show(this, $"Delete {meal.Name} from Saved Meals?", "Delete saved meal",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            S.DeleteSavedMeal(meal.Id);
            RefreshSavedMeals();
            Status.Text = $"Deleted {meal.Name} from Saved Meals.";
        });
    }

    void SavedMealsDragStart(object sender, MouseButtonEventArgs e)
    {
        dragCandidate = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as SavedMeal;
        dragStart = e.GetPosition(SavedMealsList);
    }

    void SavedMealsRightClick(object sender, MouseButtonEventArgs e)
    {
        if (ready && FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { } item)
            e.Handled = OpenSavedMealMenu(item, PlacementMode.MousePoint);
    }

    void SavedMealsKeyDown(object sender, KeyEventArgs e)
    {
        if (!ready || !IsContextMenuKey(e) || SavedMealsList.SelectedItem is not SavedMeal meal ||
            SavedMealsList.ItemContainerGenerator.ContainerFromItem(meal) is not ListBoxItem item) return;

        e.Handled = OpenSavedMealMenu(item, PlacementMode.Bottom);
    }

    bool OpenSavedMealMenu(ListBoxItem item, PlacementMode placement)
    {
        if (item.DataContext is not SavedMeal meal) return false;

        item.IsSelected = true;
        item.Focus();
        var menu = new ContextMenu { PlacementTarget = item, Placement = placement };
        menu.SetResourceReference(StyleProperty, "FoodActionMenu");
        AddMealDestinationActions(menu, destination => LogSavedMeal(meal, DateKey, destination, 1));
        menu.IsOpen = true;
        return true;
    }

    void AddSavedMeal_Click(object sender, RoutedEventArgs e)
    {
        if (ready && SavedMealsList.SelectedItem is SavedMeal meal)
            Run(() => AddSavedMealToDiary(meal));
    }

    bool AddSavedMealToDiary(SavedMeal meal, DiaryGridRow? target = null)
    {
        var date = Day.SelectedDate ?? DateTime.Today;
        var dateKey = DateKey;
        var destinations = Meals;
        if (target?.Section is { } section)
            destinations = target.Entry is { } entry ? [entry.Meal] : section.Meals;
        else if (!destinations.Contains(meal.SourceMeal))
            destinations = [.. destinations, meal.SourceMeal];

        var destination = destinations.Contains(meal.SourceMeal) ? meal.SourceMeal : destinations[0];
        var dialog = new SavedMealAddDialog(this, meal.Name, date, destinations, destination);
        if (dialog.ShowDialog() != true) return false;

        LogSavedMeal(meal, dateKey, dialog.Destination, dialog.Portions);
        return true;
    }

    void LogSavedMeal(SavedMeal meal, string dateKey, string destination, double portions)
    {
        var count = S.AddSavedMeal(meal.Id, dateKey, destination, portions);
        DiaryTabs.SelectedIndex = 0;
        RefreshDay();
        Status.Text = $"Added {meal.Name} to {DiaryMeals.DisplayName(destination)} ({count} {(count == 1 ? "food" : "foods")}).";
    }
}
