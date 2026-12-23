namespace CalorieContext.Mobile;

public partial class ProfileMetricView : Grid
{
    private ProfileMetric metric;

    public ProfileMetricView() => InitializeComponent();

    public string MetricId
    {
        get => Amount.AutomationId;
        set
        {
            Amount.AutomationId = value;
            Info.AutomationId = value + "Info";
        }
    }

    internal void Show(ProfileMetric value)
    {
        metric = value;
        Caption.Text = value.Label;
        Amount.Text = value.Amount;
        SemanticProperties.SetDescription(Info, $"Explain {value.Title}");
    }

    private async void ExplainClicked(object? sender, EventArgs e)
    {
        if (Window?.Page is { } page)
            await page.DisplayAlertAsync(metric.Title, metric.Explanation, "Got it");
    }
}
