namespace CalorieContext.Mobile;

public partial class NutrientSourcesPage : ContentPage
{
    private readonly HealthOverview health;
    private readonly string[] meals;
    private NutrientSources? report;

    internal NutrientSourcesPage(HealthOverview health)
    {
        this.health = health;
        InitializeComponent();
        Day.Text = health.Entries[0].Day.ToString("D");
        meals = health.Entries.Select(f => f.Meal).Distinct().ToArray();
        Meal.ItemsSource = new[] { "All meals" }.Concat(meals).ToArray();
        Nutrient.ItemsSource = health.Nutrients.Select(item => item.Goal.Nutrient.DisplayName).ToArray();
        Meal.SelectedIndex = 0;
        Nutrient.SelectedIndex = 0;
    }

    private void FilterChanged(object? sender, EventArgs e)
    {
        if (Meal.SelectedIndex < 0 || Nutrient.SelectedIndex < 0) return;
        report = NutrientSources.Describe(health, health.Nutrients[Nutrient.SelectedIndex].Goal,
            Meal.SelectedIndex == 0 ? null : meals[Meal.SelectedIndex - 1]);
        Total.Text = report.Total;
        Coverage.Text = report.Coverage;
        Reference.Text = report.Reference;
        Reference.IsVisible = report.Reference is not null;
        Missing.IsToggled = false;
        FilterRow.IsVisible = report.Foods.Any(food => !food.Value.HasValue);
        ShowRows();
    }

    private void MissingChanged(object? sender, ToggledEventArgs e) => ShowRows();

    private void ShowRows()
    {
        if (report is null) return;
        Foods.ItemsSource = Missing.IsToggled ? report.Foods.Where(food => !food.Value.HasValue).ToArray() : report.Foods;
    }
}
