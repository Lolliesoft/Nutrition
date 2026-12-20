using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal partial class TargetPlannerWindow
{
    private bool restoreMode = true;
    private ReportPreferences reportSettings = ReportPreferences.Empty;
    private int goalPage = -1;

    private void RecentReport_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (sender is not Button { Tag: string text } || !int.TryParse(text, out int days)) return;
        customWindow = MonthWindow.Recent(Today, days);
        monthly = null;
        goalPage = -1;
        RefreshReport();
        ShowStatus("Comparing the most recent days with the preceding period. Select a calendar date to return to month view.");
    });

    private void ReportSettings_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        new ReportSettingsWindow(this, database).ShowDialog();
        restoreMode = true;
        monthly = null;
        goalPage = -1;
        RefreshReport();
    });

    private void ShowGoals(NutritionComparison data)
    {
        if (data.Days.Length == 0) return;
        var goals = reportSettings.Goals;
        if (goals.Length == 0)
        {
            Note(GoalReview.Empty);
            var edit = Link("Set nutrient targets", "Open goals and corrections");
            edit.Click += ReportSettings_Click;
            MonthlyTables.Children.Add(edit);
            return;
        }
        var period = GoalPeriod.Select(data.Days, goalPage, reportMode == 10);
        goalPage = period.Index;
        var nav = new DockPanel { Margin = new Thickness(0, 6, 0, 4) };
        var back = Link("‹", reportMode == 10 ? "Previous week" : "Previous day");
        var next = Link("›", reportMode == 10 ? "Next week" : "Next day");
        back.MinWidth = next.MinWidth = 44;
        back.IsEnabled = goalPage + 1 < period.Count;
        next.IsEnabled = goalPage > 0;
        back.Click += (_, _) => Run(() => { goalPage++; RenderReport(); });
        next.Click += (_, _) => Run(() => { goalPage--; RenderReport(); });
        DockPanel.SetDock(next, Dock.Right);
        nav.Children.Add(back);
        nav.Children.Add(next);
        nav.Children.Add(new TextBlock { Text = period.Heading, VerticalAlignment = VerticalAlignment.Center,
            FontSize = 16, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center });
        MonthlyTables.Children.Add(nav);
        if (reportMode == 10)
        {
            Note(GoalReview.WeeklyNote);
            foreach (var item in GoalReview.Week(period.Days, goals))
            {
                AddMeter(item.Goal.Nutrient.Name, item.Goal.Label, item.Fraction, item.Complete == 0 ? "No data" :
                    $"{item.Met} of {item.Complete} met", empty: item.Complete == 0);
                Note(item.Coverage);
            }
            return;
        }

        Note(reportMode == 9 ? "Daily totals use your current goals and limits. Incomplete days are left unrated." : GoalReview.IdeasNote);
        var day = period.Latest;
        foreach (var daily in GoalReview.On(day, goals))
        {
            var field = daily.Goal.Nutrient;
            if (reportMode == 9)
            {
                var row = AddMeter(field.Name + "\n" + daily.Goal.Label, daily.Value, (daily.Amount ?? 0) / daily.Goal.Amount, daily.Status,
                    empty: daily.Success == null);
                row.Children.OfType<ProgressBar>().Single().Foreground = daily.Success switch
                {
                    true => Brushes.SeaGreen,
                    false when daily.Goal.Maximum => Brushes.IndianRed,
                    _ => Brushes.DarkGoldenrod
                };
                if (daily.Logged && daily.Amount == null)
                {
                    var missing = Link("See missing portions", "Review missing " + field.Name);
                    missing.Click += (_, _) => Run(() => { reportMode = 5; comparison = false; gapName = field.Name; RenderReport(); });
                    MonthlyTables.Children.Add(missing);
                }
                continue;
            }
            MonthlyTables.Children.Add(new TextBlock { Text = $"{field.Name} · {daily.Status}", FontWeight = FontWeights.SemiBold,
                FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 0, 2) });
            if (daily.Success != false || daily.Goal.Maximum) continue;
            var ideas = GoalReview.Ideas(data.Days.Concat(data.ComparisonDays), day.Date, daily);
            if (ideas.Length == 0) Note("No earlier portions with this nutrient in either period.");
            foreach (var food in ideas) Note($"{food.Name} · {food.Portion} · {food.Amount:0.###} {field.Unit} · {food.Day:MMM d, yyyy}");
        }
    }
}
