using System.Windows;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private void MealPlanner_Click(object sender, RoutedEventArgs e)
    {
        if (!ready || foodSearch is null) return;
        Run(() =>
        {
            var selected = Day.SelectedDate ?? DateTime.Today;
            var date = selected > DateTime.Today ? selected : DateTime.Today.AddDays(1);
            var planner = new MealPlannerWindow(this, S, foodSearch, date, healthProfile, FoodHealthForDay, RecallsFor);
            if (planner.ShowDialog() != true || planner.LoggedDate is not DateTime loggedDate) return;

            DiaryTabs.SelectedIndex = 0;
            if (Day.SelectedDate == loggedDate) RefreshDay();
            else Day.SelectedDate = loggedDate;
            int count = planner.LoggedCount;
            Status.Text = $"Added {count:N0} draft {(count == 1 ? "food" : "foods")} to the diary for {loggedDate:ddd, MMM d}.";
        });
    }
}
