using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MonthlyNutritionPage
{
    private ReportPreferences preferences = ReportPreferences.Empty;
    private Task pending = Task.CompletedTask;
    private int goalPage = -1;

    private void RememberSelection()
    {
        int nutrient = NutritionField.Food.FirstOrDefault(f => f.Name == measure)?.Index ?? -1;
        if (mode == preferences.View && nutrient == preferences.Measure) return;
        preferences = preferences with { View = mode, Measure = nutrient };
        pending = StoreAsync(pending, mode, nutrient);
    }

    private async Task StoreAsync(Task previous, int view, int nutrient)
    {
        try
        {
            await previous;
            await Task.Run(() => diary.WithReports(storage =>
            {
                storage.Remember(view, nutrient);
                return true;
            }));
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException or InvalidDataException)
        {
            Status.Text = "Couldn’t remember this view. Your report is still available.";
            Status.IsVisible = true;
        }
    }

    private async void PreferencesClicked(object? sender, EventArgs e)
    {
        if (saving || openingDay) return;
        openingDay = true;
        try
        {
            await pending;
            await Navigation.PushAsync(new ReportSettingsPage(diary));
        }
        finally { openingDay = false; }
    }

    private static void AddProgress(VerticalStackLayout container, string status, double progress, string color)
    {
        var label = new Label { Text = status, FontAttributes = FontAttributes.Bold, FontSize = 15 };
        label.SetDynamicResource(Label.TextColorProperty, color);
        container.Add(label);
        var bar = new ProgressBar { HeightRequest = 6, Progress = progress };
        bar.SetDynamicResource(ProgressBar.ProgressColorProperty, color);
        bar.SetDynamicResource(ProgressBar.BackgroundColorProperty, "AccentSurface");
        container.Add(bar);
    }

    private void RenderGoals()
    {
        if (report == null || report.Days.Length == 0) return;
        var goals = preferences.Goals;
        if (goals.Length == 0)
        {
            Hint.Text = GoalReview.Empty;
            var button = Link("Set nutrient targets");
            button.Clicked += PreferencesClicked;
            Cards.Add(button);
            return;
        }

        var period = GoalPeriod.Select(report.Days, goalPage, mode == 10);
        goalPage = period.Index;
        var nav = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        var back = Link("‹");
        var next = Link("›");
        back.IsEnabled = goalPage + 1 < period.Count;
        next.IsEnabled = goalPage > 0;
        SemanticProperties.SetDescription(back, mode == 10 ? "Previous week" : "Previous day");
        SemanticProperties.SetDescription(next, mode == 10 ? "Next week" : "Next day");
        back.Clicked += (_, _) => { goalPage++; Render(); };
        next.Clicked += (_, _) => { goalPage--; Render(); };
        nav.Add(back);
        nav.Add(new Label { Text = period.Heading, FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center }, 1);
        nav.Add(next, 2);
        Cards.Add(nav);
        if (mode == 10)
        {
            Hint.Text = GoalReview.WeeklyNote;
            foreach (var stat in GoalReview.Week(period.Days, goals))
            {
                var body = Card(stat.Goal.Nutrient.Name, stat.Goal.Label);
                AddProgress(body, stat.Summary, stat.Fraction, "WaterAccent");
                body.Add(new Label { Text = stat.Coverage, FontSize = 14 });
            }
            return;
        }
        Hint.Text = mode == 11 ? GoalReview.IdeasNote : "Daily totals use your current targets. Incomplete totals are left unrated.";
        var day = period.Latest;
        foreach (var daily in GoalReview.On(day, goals))
        {
            var field = daily.Goal.Nutrient;
            var body = Card(field.Name, daily.Goal.Label);
            if (mode == 9)
            {
                string color = daily.Success switch { true => "MealProteinText", false when daily.Goal.Maximum =>
                    "HealthAlert", false => "MealCarbsText", _ => "MutedInk" };
                AddProgress(body, daily.Value + " · " + daily.Status, daily.Fraction,
                    daily.Success == null ? "WaterAccent" : color);
                if (daily.Logged && daily.Amount == null)
                {
                    var gaps = Link("See missing portions");
                    gaps.Clicked += (_, _) => { mode = 5; measure = field.Name; comparison = false; page = 0; Render(); };
                    body.Add(gaps);
                }
                continue;
            }
            body.Add(new Label { Text = daily.Status, FontSize = 15 });
            if (daily.Success != false || daily.Goal.Maximum) continue;
            var ideas = GoalReview.Ideas(report.Days.Concat(report.ComparisonDays), day.Date, daily);
            if (ideas.Length == 0)
                body.Add(new Label { Text = "No earlier portions with this nutrient in either period.", FontSize = 14 });
            foreach (var food in ideas)
            {
                body.Add(new Label { Text = food.Name, FontAttributes = FontAttributes.Bold });
                body.Add(new Label { Text = $"{food.Portion} · {food.Amount:0.###} {field.Unit} · {food.Day:MMM d, yyyy}", FontSize = 14 });
            }
        }
    }
}
