namespace CalorieContext.Mobile;

internal sealed class WorkoutDayInsightsView : VerticalStackLayout
{
    private readonly RecapView rows = new() { IdPrefix = "WorkoutDay" };

    public WorkoutDayInsightsView()
    {
        IsVisible = false;
        Spacing = 6;
        var heading = new Label { Text = WorkoutDayInsights.Title, FontSize = 19, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        this.Add(heading);
        var description = new Label { Text = WorkoutDayInsights.Description + " Tap a row to review dates." };
        description.SetDynamicResource(StyleProperty, "Caption");
        this.Add(description);
        this.Add(rows);
    }

    internal void Show(WorkoutDayInsights? insights, Func<DateOnly, Task> openDay)
    {
        IsVisible = insights != null;
        if (insights != null) rows.Show([insights.Net, insights.Protein], openDay);
    }
}
