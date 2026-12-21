namespace CalorieContext.Mobile;

internal static class FilterButtons
{
    internal static void Select(Button button, bool selected)
    {
        button.SetDynamicResource(VisualElement.BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
    }
}
