namespace CalorieContext.Mobile;

public partial class MealImpactPage : ContentPage
{
    private readonly MealImpact[] meals;
    private bool expanded;

    internal MealImpactPage(MealImpact[] meals, bool preview)
    {
        this.meals = meals;
        InitializeComponent();
        Day.Text = meals[0].Day.ToString("ddd, MMM d, yyyy");
        Basis.Text = preview ? (meals[0].Planned ? "Planned day → with these foods" : "Logged day → with these foods")
            : "Day without selected meal → whole logged day";
        Meal.ItemsSource = meals.Select(m => m.Meal).ToArray();
        Meal.SelectedIndex = 0;
    }

    private async void MealChanged(object? sender, EventArgs e)
    {
        if (Meal.SelectedIndex < 0) return;
        expanded = false;
        ShowChecks();
        BindableLayout.SetItemsSource(Breakdown, meals[Meal.SelectedIndex].Rows);
        await Scroll.ScrollToAsync(0, 0, false);
    }

    private void ExpandClicked(object? sender, EventArgs e)
    {
        expanded = !expanded;
        ShowChecks();
    }

    private void ShowChecks()
    {
        var checks = meals[Meal.SelectedIndex].Checks;
        Expand.IsVisible = checks.Report.Length > 0;
        Expand.Text = expanded ? "Hide checks  ▴" : "Show checks  ▾";
        Report.Text = expanded ? checks.Report : checks.Alerts.Count > 0 ? $"{checks.Alerts.Count} to review · {checks.Alerts[0]}"
            : checks.Details.Count > 0 ? "View checks against your saved settings."
            : "Set up checks in Health to see alerts here.";
    }
}
