namespace CalorieContext.Mobile;

public partial class PackageLabelCheckView : ContentView
{
    private readonly PackageLabelCheck check;

    internal PackageLabelCheckView(PackageLabelReview review, PackageLabelCheck check, string? food = null)
    {
        this.check = check;
        InitializeComponent();
        CheckName.Text = food is null ? check.Name : $"{food} · {check.Name}";
        Summary.Text = check.Summary;
        Summary.AutomationId = $"{check.Name}LabelCheckSummary";
        Evidence.Text = check.Reason;
        LabelSource.Text = review.Source;
        IngredientText.Text = review.Ingredients;
        LabelSource.IsVisible = IngredientText.IsVisible = review.Ingredients is not null;
        ReferenceButton.Text = check.Reference.Title;
        WhyButton.AutomationId = $"Why{check.Name}LabelCheck";
        SetWhyDescription();
    }

    private void WhyClicked(object? sender, EventArgs e)
    {
        Details.IsVisible = !Details.IsVisible;
        WhyButton.Text = Details.IsVisible ? "Hide" : "Why?";
        SetWhyDescription();
    }

    private void SetWhyDescription() => SemanticProperties.SetDescription(WhyButton, Details.IsVisible
        ? $"Hide {check.Name.ToLowerInvariant()} label check details"
        : $"Explain {check.Name.ToLowerInvariant()} label check");

    private async void ReferenceClicked(object? sender, EventArgs e) =>
        await Browser.Default.OpenAsync(new Uri(check.Reference.Url), BrowserLaunchMode.External);
}
