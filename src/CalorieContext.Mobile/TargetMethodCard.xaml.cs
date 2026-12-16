namespace CalorieContext.Mobile;

public partial class TargetMethodCard : Grid
{
    public TargetMethodCard() => InitializeComponent();

    internal void Configure(TargetMethod method, AppGlyph icon, string description, EventHandler clicked)
    {
        Icon.Symbol = icon;
        Heading.Text = method.ToString();
        Detail.Text = description;
        ActionButton.AutomationId = $"Choose{method}";
        SemanticProperties.SetDescription(ActionButton, $"{method}. {description}");
        ActionButton.Clicked += clicked;
    }

    internal void SetAvailable(bool available)
    {
        ActionButton.IsEnabled = available;
        Opacity = available ? 1 : 0.6;
    }
}
