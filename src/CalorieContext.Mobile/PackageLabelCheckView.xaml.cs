namespace CalorieContext.Mobile;

public partial class PackageLabelCheckView : ContentView
{
    private readonly PackageLabelCheck check;

    internal PackageLabelCheckView(PackageLabelReview review, PackageLabelCheck check, string? food = null)
    {
        this.check = check;
        InitializeComponent();
        CheckName.Text = food is null ? check.Name : $"{food} · {check.Name}";
        Summary.Text = check.IsAlert ? $"Alert · {check.Summary}" : check.Summary;
        if (check.IsAlert)
        {
            CheckGlyph.Symbol = AppGlyph.Alert;
            CheckGlyph.SetDynamicResource(GlyphView.TintProperty, "HealthAlert");
        }
        Summary.AutomationId = $"{check.Name}LabelCheckSummary";
        Evidence.Text = check.Reason;
        LabelSource.Text = review.Source;
        IngredientText.Text = review.Ingredients;
        LabelSource.IsVisible = IngredientText.IsVisible = check.UsesLabel && review.Ingredients is not null;
        Verification.IsVisible = check.UsesLabel;
        ReferenceButton.Text = check.Reference?.Title;
        ReferenceButton.IsVisible = check.Reference is not null;
        WhyButton.AutomationId = $"Why{check.Name}LabelCheck";
        SetWhyDescription();
    }

    private void WhyClicked(object? sender, EventArgs e)
    {
        Details.IsVisible = !Details.IsVisible;
        SetWhyDescription();
    }

    private void SetWhyDescription() => SemanticProperties.SetDescription(WhyButton, Details.IsVisible
        ? $"Hide {check.Name.ToLowerInvariant()} check details"
        : $"Explain {check.Name.ToLowerInvariant()} {(check.IsAlert ? "alert" : "check")}");

    private async void ReferenceClicked(object? sender, EventArgs e)
    {
        if (check.Reference is { } reference)
            await Browser.Default.OpenAsync(new Uri(reference.Url), BrowserLaunchMode.External);
    }
}
